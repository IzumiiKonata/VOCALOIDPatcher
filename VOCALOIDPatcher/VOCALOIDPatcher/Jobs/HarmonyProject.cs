using System;
using System.Collections.Generic;
using System.Linq;
using VOCALOIDPatcher.Patch.Patches;
using Yamaha.VOCALOID;
using Yamaha.VOCALOID.VSM;

namespace VOCALOIDPatcher.Jobs;

internal sealed class HarmonyProject
{
    private readonly WIVSMSequence sequence;
    private readonly WIVSMMidiPart source;
    private readonly WIVSMNote[] selected;
    private readonly bool partial;
    private readonly List<Voice> voices = new();
    private bool auditionAlternatives;
    private static HarmonyProject? last;
    internal readonly HarmonyEngine Engine;
    internal readonly Backing[] Backings;
    internal readonly int FirstBar;
    internal readonly double Tempo;
    internal bool HasHarmonyAlternatives => auditionAlternatives && voices.Count > 1 && voices.All(v => v.Style >= 0);

    internal double Time(long tick) => sequence.GetTimeFromTick(new VSMAbsTick(tick));

    private sealed record Pair(LeadNote Lead, nint Target, int Generated, bool Split, string Phonemes);
    private sealed record Voice(WIVSMMidiTrack Track, WIVSMMidiPart Part, int Style,
        Dictionary<nint, Pair> Pairs);

    internal static HarmonyProject? Current()
    {
        var seq = App.Shared?.Document?.Sequence;
        if (seq?.VSMSequence is not { } vsm || seq.ActiveMidiPart is not { } part)
            return null;
        var notes = (part.HasSelectedNote ? part.SelectedNotes : part.Notes)
            .Where(n => !n.Mute).OrderBy(n => n.AbsPosTick.Value).ToArray();
        return notes.Length == 0 ? null : new HarmonyProject(vsm, part, notes);
    }

    private static LeadNote Snapshot(WIVSMNote note) =>
        new(note.AbsPosTick.Value, note.AbsEndTick.Value, note.NoteNumber, note.Lyric);

    private HarmonyProject(WIVSMSequence seq, WIVSMMidiPart part, WIVSMNote[] notes)
    {
        sequence = seq;
        source = part;
        selected = notes;
        partial = part.HasSelectedNote;
        var lead = notes.Select(Snapshot).ToArray();
        FirstBar = seq.GetMostRecentBarFromTick(notes[0].AbsPosTick);
        var bars = new List<Bar>();
        var meters = seq.TimeSigs.Select(t => (t.PosBar, t.Value.Numer)).OrderBy(t => t.PosBar).ToArray();
        long lastTick = lead.Max(n => n.End);
        for (int bar = FirstBar; ; bar++)
        {
            var start = seq.GetTickFromBar(bar);
            var end = seq.GetTickFromBar(bar + 1);
            if (end <= start || bars.Count >= 10000)
                throw new InvalidOperationException();
            var measure = new Bar(start.Value, end.Value, seq.GetTimeFromTick(start), seq.GetTimeFromTick(end));
            int slots = meters.LastOrDefault(t => t.PosBar <= bar).Numer;
            if (slots <= 0)
                slots = measure.Slots;
            bars.Add(measure with { Times = Enumerable.Range(0, slots + 1)
                .Select(i => seq.GetTimeFromTick(new VSMAbsTick(start.Value + (end.Value - start.Value) * i / slots)))
                .ToArray() });
            if (end.Value >= lastTick)
                break;
        }
        var selectedIds = notes.Select(n => n.CppObjPtr).ToHashSet();
        // Notes outside the selection can still be the chords played by this part.
        var samePart = part.Notes.Where(n => !n.Mute && !selectedIds.Contains(n.CppObjPtr))
            .Select(Snapshot);
        var backing = seq.MidiParts.Where(p => !p.Equals(part) && !p.Mute &&
                p.Parent?.IsChannelMute != true && p.AbsEndTick.Value > bars[0].Start &&
                p.AbsPosTick.Value < bars[^1].End)
            .SelectMany(p => p.Notes).Where(n => !n.Mute).Select(Snapshot)
            .Concat(samePart).ToArray();
        Engine = new HarmonyEngine(lead, bars.ToArray(), backing);
        Backings = seq.AudioParts.Where(p => !p.Mute && p.Parent?.IsChannelMute != true &&
                p.EndSec > bars[0].From && p.BeginSec < bars[^1].To)
            .Select(p => new Backing(p.PartFilePath, seq.GetTimeFromTick(p.AbsPosTick),
                p.BeginSec, p.EndSec, p.Name))
            .OrderByDescending(a => Math.Min(a.End, bars[^1].To) - Math.Max(a.Begin, bars[0].From)).ToArray();
        Tempo = seq.Tempos.FirstOrDefault()?.Bpm ?? 120;
    }

    private void CheckSource()
    {
        if (!sequence.Equals(App.Shared?.Document?.Sequence?.VSMSequence) ||
            !sequence.MidiParts.Any(p => p.Equals(source)))
            throw new InvalidOperationException();
    }

    private void Edit(Action action)
    {
        CheckSource();
        using (var transaction = new Transaction(sequence) { Result = false })
        {
            action();
            transaction.Result = true;
        }
        ShowOtherTracksNotesPatch.RefreshPianoroll();
    }

    private static void Require(bool success)
    {
        if (!success)
            throw new InvalidOperationException();
    }

    internal void Align(int backingIndex, double bpm, double beat)
    {
        var backing = Backings[backingIndex];
        Require(beat >= backing.Begin && beat < backing.End);
        Edit(() =>
        {
            var tempo = sequence.Tempos.Single();
            var audio = sequence.AudioParts.Single(p => p.PartFilePath == backing.Path &&
                p.BeginSec == backing.Begin && p.EndSec == backing.End);
            var track = audio.Parent ?? throw new InvalidOperationException();
            var offset = beat - backing.Origin;
            var target = sequence.GetTickFromTime(beat);
            var bar = sequence.GetMostRecentBarFromTick(target);
            var before = sequence.GetTickFromBar(bar);
            var after = sequence.GetTickFromBar(bar + 1);
            long downbeat = target - before < after - target ? before.Value : after.Value;
            tempo.Value = checked((int)Math.Round(bpm * 100));
            var position = new VSMAbsTick(downbeat - (long)Math.Round(offset * bpm * 8));
            Require(position.Value >= 0);
            Require(track.MovePart(position, track, audio));
        });
    }

    internal void Generate(int[][] pitches, int[] styles, string[] names, double width,
        Dictionary<long, int>[]? continuations = null, bool simultaneous = false)
    {
        var created = new List<Voice>();
        Edit(() =>
        {
            var original = source.Notes.OrderBy(n => n.AbsPosTick.Value).ToArray();
            var byId = original.ToDictionary(n => n.CppObjPtr);
            Require(selected.Select(n => Snapshot(byId[n.CppObjPtr])).SequenceEqual(Engine.Notes));
            var indices = selected.Select((n, i) => (n.CppObjPtr, i)).ToDictionary(x => x.CppObjPtr, x => x.i);
            var parent = source.Parent ?? throw new InvalidOperationException();
            for (int v = 0; v < pitches.Length; v++)
            {
                var track = sequence.InsertTrackEx(sequence.NumTrack, parent.Type, names[v]) as WIVSMMidiTrack
                    ?? throw new InvalidOperationException();
                InitializeTrack(track, parent);
                var part = track.DuplicatePart(source.AbsPosTick, source) ?? throw new InvalidOperationException();
                Require(part.SetName(names[v]));
                if (width == 0)
                    ClearInheritedPitch(part);
                var copy = part.Notes.OrderBy(n => n.AbsPosTick.Value).ToArray();
                Require(copy.Length == original.Length);
                var pairs = new Dictionary<nint, Pair>();
                for (int i = 0; i < copy.Length; i++)
                {
                    var note = copy[i];
                    var id = original[i].CppObjPtr;
                    if (!indices.TryGetValue(id, out var index) || pitches[v][index] < 0)
                    {
                        Require(part.RemoveNote(note));
                        continue;
                    }
                    int pitch = pitches[v][index];
                    if (note.NoteNumber != pitch)
                        Require(note.SetNoteNumber(pitch));
                    bool split = false;
                    if (styles[v] == 1 && continuations != null)
                    {
                        var segment = note;
                        foreach (var (tick, next) in continuations[v])
                        {
                            if (tick <= segment.AbsPosTick.Value || tick >= segment.AbsEndTick.Value)
                                continue;
                            segment = part.DivideNote(segment, new VSMRelTick(tick - part.AbsPosTick.Value))
                                ?? throw new InvalidOperationException();
                            segment.IsProtected = false;
                            Require(segment.SetLyricsAndPhonemesAndNormalizePhonemes("-", segment.LangID));
                            Require(segment.SetNoteNumber(next));
                            split = true;
                        }
                    }
                    pairs.Add(id, new Pair(Engine.Notes[index], note.CppObjPtr, pitch, split, note.Phonemes));
                }
                if (width > 0)
                    DoubleTrack(track, part, v == 0 ? -1 : 1, width);
                else
                    Require(part.SetMute(!simultaneous && v != 0));
                created.Add(new Voice(track, part, styles[v], pairs));
            }
        });
        voices.AddRange(created);
        auditionAlternatives = !simultaneous && width == 0;
        if (width == 0)
            last = this;
    }

    private static void InitializeTrack(WIVSMMidiTrack track, WIVSMMidiTrack parent)
    {
        var bank = parent.ActiveVoiceBank() ?? throw new InvalidOperationException();
        Require(App.EffectEngine?.AddEffectBlockIfNoExist(track) != null);
        Require(track.SetVoiceBank(bank));
        Require(track.SetVoiceTypeID(string.IsNullOrEmpty(parent.VoiceTypeID)
            ? bank.DefaultVoiceTypeID : parent.VoiceTypeID));
        var effects = track.EffectManager ?? throw new InvalidOperationException();
        var style = effects.GetVoiceDefaultStyle(bank);
        if (style != null)
        {
            track.SetStyleName(style.Name);
            track.SetStylePresetID(style.Id);
            effects.InsertVoiceDefaultStyleEffects(bank);
        }
        Require(track.ComplementMidiEffectParameters());
    }

    private static void ClearInheritedPitch(WIVSMMidiPart part)
    {
        foreach (var type in new[] { VSMControllerType.PitchBend, VSMControllerType.PitchBendSens,
                     VSMControllerType.PitchBendHmm })
        {
            for (ulong i = part.GetNumController(type); i > 0; i--)
            {
                var point = part.GetController(type, i - 1) ?? throw new InvalidOperationException();
                if (point.RelPosTick.Value == 0)
                    point.Value = part.DefaultControllerValue(type);
                else
                    Require(part.RemoveController(point));
            }
        }
        var defaults = part.IsAi ? part.GetDefaultAiNoteExpression() : default;
        foreach (var note in part.Notes)
        {
            if (note.NumDirectPitches > 0)
                Require(note.ClearDirectPitches(WIVSMNote.DirectPitchClearingBeginTick, WIVSMNote.DirectPitchClearingEndTick));
            if (!part.IsAi)
                continue;
            var expression = note.GetAiNoteExpression();
            var original = expression;
            expression.PitchFine = defaults.PitchFine;
            expression.PitchDriftStart = defaults.PitchDriftStart;
            expression.PitchDriftEnd = defaults.PitchDriftEnd;
            expression.PitchScalingCenter = defaults.PitchScalingCenter;
            expression.PitchScalingOrigin = defaults.PitchScalingOrigin;
            expression.PitchTransitionStart = defaults.PitchTransitionStart;
            expression.PitchTransitionEnd = defaults.PitchTransitionEnd;
            if (!expression.Equals(original))
                Require(note.SetAiNoteExpression(expression));
        }
    }

    private static void SetPitch(WIVSMNote note, int pitch)
    {
        if (pitch == note.NoteNumber)
            return;
        int difference = pitch - note.NoteNumber;
        var points = note.DirectPitches.ToArray();
        Require(note.SetNoteNumber(pitch));
        foreach (var point in points)
            if (point.Value != WIVSMNote.UnsetDirectPitchValue)
                Require(note.SetDirectPitch(new VSMRelTick(point.Tick), point.Value + difference * 100));
    }

    private static void DoubleTrack(WIVSMMidiTrack track, WIVSMMidiPart part, int side, double width)
    {
        int pan = (int)Math.Round(side * width * 64);
        foreach (var point in track.Panpots)
            point.Value = pan;
        if (track.Panpots.Count == 0)
            Require(track.InsertPanpot(new VSMRelTick(0), pan) != null);
        var notes = part.Notes.OrderBy(n => n.RelPosTick.Value).ToArray();
        for (int i = notes.Length - 1; i >= 0; i--)
        {
            var note = notes[i];
            long length = note.DurationTick.Value;
            long gap = (i == notes.Length - 1 ? part.DurationTick.Value : notes[i + 1].RelPosTick.Value)
                - note.RelEndTick.Value;
            int delay = (int)Math.Round(width * (side < 0 ? 5 : 13) * (1 + .3 * Math.Sin(i * 2.1)));
            if (gap > 0 && delay > 0)
                Require(part.MoveNote(note.RelPosTick + Math.Min(gap, delay), note));
            if (length < 180)
                continue;
            var positions = note.GetPhonemePositions();
            if (positions.Count > 1)
            {
                int index = positions.Count - 1;
                var limit = note.GetAcceptablePhonemePositionRange(index);
                int shifted = positions[index] + side * (int)Math.Round(width * 6);
                if (shifted >= limit.Begin && shifted <= limit.End)
                    note.SetEditedPhonemePosition(index, new VSMRelTick(shifted));
            }
            if (note.NumDirectPitches == 0)
            {
                float delta = (float)(side * width * (.035 + .018 * Math.Sin(i * 1.7)));
                note.SetDirectPitch(new VSMRelTick(length / 3), VSMScore.GetPitchFromRawNoteNumber(note.NoteNumber + delta));
                note.SetDirectPitch(new VSMRelTick(length * 2 / 3), VSMScore.GetPitchFromRawNoteNumber(note.NoteNumber + delta * 1.3f));
            }
            if (note.VibratoDurationTick.Value > 0)
                note.SetVibratoDuration(new VSMRelTick((long)(note.VibratoDurationTick.Value * (1 + side * width * .09))));
        }
    }

    internal static HarmonyProject? Linked()
    {
        var current = App.Shared?.Document?.Sequence;
        return last != null && last.sequence.Equals(current?.VSMSequence) &&
            last.source.Equals(current?.ActiveMidiPart) ? last : null;
    }

    internal void Sync(bool lyricsOnly)
    {
        var updated = new List<Dictionary<nint, Pair>>();
        Edit(() =>
        {
            var lead = source.Notes.ToDictionary(n => n.CppObjPtr);
            Require(partial || lead.Values.Count(n => !n.Mute) == selected.Length);
            foreach (var voice in voices)
            {
                Require(sequence.HasTrack(voice.Track) && voice.Track.HasPart(voice.Part));
                var targets = voice.Part.Notes.ToDictionary(n => n.CppObjPtr);
                var pairs = new Dictionary<nint, Pair>();
                var changes = new List<(WIVSMNote Note, LeadNote Before, LeadNote After)>();
                foreach (var (id, pair) in voice.Pairs)
                {
                    var note = targets[pair.Target];
                    var current = Snapshot(lead[id]);
                    var before = pair.Lead;
                    bool manualPhonemes = note.Phonemes != pair.Phonemes || note.IsProtected;
                    if (current.Lyric != before.Lyric && note.Lyric == before.Lyric && !manualPhonemes)
                        Require(note.SetLyricsAndPhonemesAndNormalizePhonemes(current.Lyric, note.LangID));
                    int generated = pair.Generated;
                    if (!lyricsOnly && current.Pitch != before.Pitch && note.NoteNumber == generated)
                    {
                        generated = Math.Clamp(generated + current.Pitch - before.Pitch, 0, 127);
                        SetPitch(note, generated);
                    }
                    if (current.Start != before.Start || current.End != before.End)
                    {
                        Require(!pair.Split);
                        changes.Add((note, before, current));
                    }
                    pairs.Add(id, pair with
                    {
                        Lead = lyricsOnly ? current with { Pitch = before.Pitch } : current,
                        Generated = generated,
                        Phonemes = manualPhonemes ? pair.Phonemes : note.Phonemes
                    });
                }
                foreach (var (note, before, after) in changes)
                {
                    Require(note.AbsPosTick.Value == before.Start && note.AbsEndTick.Value == before.End);
                    long duration = after.End - after.Start;
                    if (duration < note.DurationTick.Value)
                        Require(note.SetDuration(new VSMRelTick(duration)));
                }
                foreach (var (note, before, after) in changes.OrderBy(c => c.After.Start > c.Before.Start
                    ? -c.Before.Start : c.Before.Start))
                {
                    if (before.Start != after.Start)
                        Require(voice.Part.MoveNote(new VSMRelTick(after.Start - voice.Part.AbsPosTick.Value), note));
                }
                foreach (var (note, _, after) in changes)
                    if (note.DurationTick.Value != after.End - after.Start)
                        Require(note.SetDuration(new VSMRelTick(after.End - after.Start)));
                updated.Add(pairs);
            }
        });
        for (int i = 0; i < voices.Count; i++)
            voices[i] = voices[i] with { Pairs = updated[i] };
    }

    internal void Audition(int index)
    {
        Edit(() =>
        {
            for (int i = 0; i < voices.Count; i++)
            {
                var voice = voices[i];
                Require(sequence.HasTrack(voice.Track) && voice.Track.HasPart(voice.Part));
                if (voice.Part.Mute != (i != index))
                    Require(voice.Part.SetMute(i != index));
            }
        });
    }

    internal void Keep(int index)
    {
        Edit(() =>
        {
            foreach (var voice in voices)
            {
                Require(sequence.HasTrack(voice.Track) && voice.Track.HasPart(voice.Part));
                if (voice == voices[index])
                {
                    if (voice.Part.Mute)
                        Require(voice.Part.SetMute(false));
                }
                else
                {
                    Require(voice.Track.NumParts == 1);
                    Require(sequence.RemoveTrack(voice.Track));
                }
            }
        });
        var keep = voices[index];
        voices.Clear();
        voices.Add(keep);
    }
}
