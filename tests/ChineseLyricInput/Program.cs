using System.IO;
using System.Runtime.InteropServices;
using HarmonyLib;
using VOCALOIDPatcher.Config;
using VOCALOIDPatcher.Jobs;
using VOCALOIDPatcher.Lyrics;
using VOCALOIDPatcher.Patch;
using VOCALOIDPatcher.Patch.Patches;
using Yamaha.VOCALOID;
using Yamaha.VOCALOID.G2PA;
using Yamaha.VOCALOID.VDM;
using Yamaha.VOCALOID.VSM;

internal static class Program
{
    private const string Editor = @"C:\Program Files\VOCALOID7\Editor";
    private const string ExpLib = @"C:\Program Files\Common Files\VOCALOID7\ExpLib";
    private const int Chinese = (int)VSMLanguageID.Chinese;
    private static int checks;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern nint AddDllDirectory(string path);

    private static void Check(bool condition, string name)
    {
        if (!condition) throw new InvalidOperationException(name);
        checks++;
    }

    [STAThread]
    private static void Main()
    {
        foreach (var (text, expected) in new (string, string?)[]
        {
            ("你", "ni"), ("你好，世界！", "ni hao shi jie"), ("我爱音乐", "wo ai yin yue"),
            ("重 庆 银 行", "chong qing yin hang"), ("长大，快乐", "zhang da kuai le"),
            ("你-好－啊", "ni - hao - a"), ("女绿略虐", "nv lv lve nve"),
            ("ni好  lu:e 你", "ni hao lu:e ni"), ("嗯，哟", "en you"),
            ("你\r\n好", "ni hao"), ("ni hao", null), ("-", null), ("", null),
            ("音楽です", null), ("한字", null), ("你🙂好", null), ("𠮷", null)
        })
            Check(ChineseLyrics.Parse(text)?.Pinyin == expected, text + " => " + ChineseLyrics.Parse(text)?.Pinyin);
        Console.WriteLine($"Text checks passed: {checks}");

        Check(AddDllDirectory(Editor) != 0, "Editor directory");
        NativeLibrary.SetDllImportResolver(typeof(App).Assembly, (name, _, _) =>
        {
            string path = Path.Combine(Editor, name + ".dll");
            return File.Exists(path) ? NativeLibrary.Load(path) : 0;
        });
        var harmony = new Harmony("Patcher.ChineseLyricInput.Tests");
        foreach (PatchBase patch in new PatchBase[]
            { new ChineseLyricInputPatch(), new ChineseLyricLanguagePatch(), new ChineseLyricCandidatePatch(),
              new ChineseRangeNormalizationPatch(), new ChinesePartNormalizationPatch(), new ChineseTrackNormalizationPatch() })
            Check(patch.Apply(harmony, "ChineseLyricInput"), patch.FailureReason ?? patch.PatchName);

        var error = VDMError.None;
        using var db = DatabaseManagerIF.CreateDatabaseManager("PatcherLyricsTest", ExpLib, ref error)
            ?? throw new InvalidOperationException(error.ToString());
        using var factory = new G2PAManagerIF();
        using var chs = factory.CreateManager(G2PAManagerLangID.CHS, Editor)!;
        using var manager = WVSMModuleIF.CreateManager("PatcherLyricsTest", "1.0")!;
        manager.SetDatabaseManager(db);
        manager.SetMaxNumMidiTrack(16);
        var service = manager.PhonemeService!;
        service.SetG2PAManagerIF(factory.Handle);
        Check(service.SetG2PAManager(Chinese, chs.Handle), "Chinese G2PA");
        service.SetLangPriority(Chinese, false, 100);
        service.SetUserDefaultVoiceBankNativeLangID(VSMLanguageID.Chinese);
        typeof(App).GetProperty(nameof(App.DatabaseManager))!.SetValue(null, db);
        typeof(App).GetProperty(nameof(App.PhonemeService))!.SetValue(null, service);

        int banks = 0;
        foreach (var type in new[] { VDMVoiceBankType.Dse, VDMVoiceBankType.Dnn })
        {
            var bank = db.GetVoiceBankByLangID(Chinese, type);
            if (bank == null) continue;
            CheckBank(manager, bank, type == VDMVoiceBankType.Dnn ? VSMTrackType.MidiAi : VSMTrackType.Midi);
            banks++;
        }
        Check(banks > 0, "At least one installed Chinese voicebank is required");
        Console.WriteLine($"Passed {checks} checks with {banks} voicebanks");
    }

    private static void CheckBank(WIVSMSequenceManager manager, VoiceBank bank, VSMTrackType type)
    {
        Console.WriteLine($"{type} {bank.Name}");
        var data = new VSMSequenceData(VSMSamplingRate._44100, 16, 20, false);
        var seq = manager.CreateSequence(data)!;
        var temp = Directory.CreateTempSubdirectory("PatcherLyricsTest-");
        try
        {
            var track = (WIVSMMidiTrack)seq.InsertTrackEx(0, type, "test")!;
            Check(track.SetVoiceBank(bank), "Set bank");
            var part = track.InsertPart(new VSMAbsTick(0), new VSMRelTick(4800), "test")!;
            for (int i = 0; i < 10; i++)
                part.InsertNote(new VSMRelTick(i * 480), new VSMNoteEvent(480, 60, 64),
                    part.GetDefaultNoteExpression(), part.GetDefaultAiNoteExpression(), "la", "l a", true, Chinese);
            seq.Commit();
            WIVSMNote Note(ulong i) => part.GetNote(i)!;
            string Lyrics() => string.Join(" ", part.Notes.Select(n => n.Lyric));

            Check(ChineseLyricInput.IsChineseVoice(Note(0)), "Bank language");
            if (type == VSMTrackType.Midi)
            {
                var japanese = App.DatabaseManager!.GetVoiceBankByLangID((int)VSMLanguageID.Japanese, VDMVoiceBankType.Dse);
                if (japanese != null)
                {
                    Check(track.SetVoiceBank(japanese), "Switch to Japanese bank");
                    Check(ChineseLyricInput.Prepare(Note(0), "日本") == null, "Japanese bank");
                    seq.Rollback();
                }
            }
            if (bank.NativeLangID != Chinese)
            {
                Note(0).LangID = bank.NativeLangID;
                Check(ChineseLyricInput.Prepare(Note(0), "日本") == null, "Non-Chinese AI note");
                seq.Rollback();
            }
            Settings.ChineseLyricInput = false;
            Check(ChineseLyricInput.Prepare(Note(0), "你好") == null, "Disabled");
            Check(Note(0).SetLyricsAndPhonemesAndNormalizePhonemes("你", Chinese)
                && Note(0).Phonemes != "n i", "Disabled native commit");
            seq.Rollback();
            Settings.ChineseLyricInput = true;
            Check(!JobTools.ReplaceSyllable(seq, [Note(0), Note(2)], "你好") && !seq.IsStaged,
                "No phrase overflow in Replace Lyrics");
            Check(JobTools.ReplaceSyllable(seq, [Note(0), Note(2)], "你") && Note(0).Lyric == "你"
                && Note(0).Phonemes == "n i" && Note(1).Lyric == "la" && Note(2).Phonemes == "n i",
                "Disjoint selection with Hanzi");
            seq.Undo();
            Check(JobTools.ReplaceSyllable(seq, [Note(1)], "nv") && Note(1).Phonemes == "n y", "Replace with pinyin");
            seq.Undo();
            Check(Note(0).SetLyricsAndPhonemesAndNormalizePhonemes("音")
                && Note(1).SetLyricsAndPhonemesAndNormalizePhonemes("乐")
                && Note(1).Phonemes == "yE_r" && Note(0).Lyric == "音" && Note(1).Lyric == "乐",
                "Single character context");
            Check(Note(2).SetLyricsAndPhonemesAndNormalizePhonemes("快乐")
                && Note(3).Lyric == "乐" && Note(3).Phonemes == "l 7", "Alternate pronunciation in phrase");
            Check(Note(0).Phonemes == "i_n" && Note(1).Phonemes == "yE_r", "Earlier readings");
            seq.Rollback();
            Check(Note(0).SetLyricsAndPhonemesAndNormalizePhonemes("你 hao - wo爱")
                && Lyrics() == "你 hao - wo 爱 la la la la la", "Mixed pinyin and Hanzi " + Lyrics());
            seq.Rollback();
            Check(Note(0).SetLyricsAndPhonemesAndNormalizePhonemes("你 ABC 好")
                && Lyrics() == "你 ABC 好 la la la la la la la", "Latin text and Hanzi " + Lyrics());
            seq.Rollback();
            var choices = Note(0).CandidatePhonemes("乐");
            var readings = choices.Select(c => c.SyllableSegs.Single().Phonemes).ToArray();
            Check(readings.Contains("l 7") && readings.Contains("yE_r"), "Candidates " + string.Join(",", readings));
            Check(choices.All(c => c.SyllableSegs[0].Syllable == "乐"), "Hanzi candidate labels");
            var yue = choices.First(c => c.SyllableSegs[0].Phonemes == "yE_r");
            var (success, next) = Note(0).SetSyllables(yue.SyllableSegs, yue.LangID);
            Check(success && Note(0).NormalizeRangedPhonemes(next) && Note(0).Lyric == "乐"
                && Note(0).Phonemes == "yE_r", "Selected pronunciation");
            Check(Note(1).SetLyricsAndPhonemesAndNormalizePhonemes("你") && Note(0).Phonemes == "yE_r"
                && Note(0).Lyric == "乐" && Note(1).Lyric == "你", "Neighbor after candidate");
            seq.Rollback();

            Check(Note(9).SetLyricsAndPhonemesAndNormalizePhonemes("你好") && Note(9).Lyric == "你"
                && Note(8).Lyric == "la" && part.NumNotes == 10, "End of part");
            seq.Rollback();
            Check(Note(0).SetLyricsAndPhonemesAndNormalizePhonemes("我爱音乐，重庆-银行"), "Commit lyrics");
            const string expected = "我 爱 音 乐 重 庆 - 银 行 la";
            Check(Lyrics() == expected, Lyrics());
            Check(part.Notes.All(n => n.IsValidPhonemes && !n.IsProtected && n.Phonemes != "a"), "Phonemes");
            seq.Commit();
            seq.Undo();
            Check(part.Notes.All(n => n.Lyric == "la"), "Undo");
            seq.Redo();
            Check(Lyrics() == expected, "Redo");
            Check(Note(0).SetLyricsAndPhonemesAndNormalizePhonemes("你")
                && Note(0).Lyric == "你" && Note(0).Phonemes == "n i"
                && Note(3).Lyric == "乐" && Note(3).Phonemes == "yE_r", "Correct and revoice a Hanzi");
            seq.Rollback();
            Check(Note(9).SetLyricsAndPhonemesAndNormalizePhonemes("女", Chinese)
                && Note(9).Lyric == "女" && Note(9).Phonemes == "n y", "Explicit Chinese");
            seq.Commit();
            Note(9).IsProtected = true;
            Check(Note(9).SetLyricsAndPhonemesAndNormalizePhonemes("你")
                && Note(9).Phonemes == "n y" && Note(9).IsProtected, "Lock");
            seq.Rollback();

            var state = part.Notes.Select(n => (n.Lyric, n.Phonemes, n.LangID, n.IsProtected)).ToArray();
            Check(string.Concat(state.Select(x => x.Lyric)) == "我爱音乐重庆-银行女", "Project text");
            Check(state.All(x => !x.IsProtected), "No forced lock");
            Check(track.NormalizeAllPhonemes() && state.SequenceEqual(part.Notes.Select(n =>
                (n.Lyric, n.Phonemes, n.LangID, n.IsProtected))), "Full track normalization");
            if (seq.IsStaged) seq.Commit();
            Check(seq.Save(temp.FullName, false), "Save");
            var copy = manager.OpenSequence(Path.Combine(temp.FullName, "Project", "sequence.json"), Editor, data)!;
            try
            {
                var loaded = copy.MidiParts.Single();
                Check(Yamaha.VOCALOID.Sequence.ComplementMidiPart(loaded), "Normalize loaded part");
                Check(state.SequenceEqual(loaded.Notes.Select(n => (n.Lyric, n.Phonemes, n.LangID, n.IsProtected))), "Round trip");
                Check(loaded.GetNote(9)!.SetLyricsAndPhonemesAndNormalizePhonemes("好")
                    && loaded.GetNote(9)!.Lyric == "好" && loaded.GetNote(9)!.Phonemes == "x AU"
                    && loaded.GetNote(3)!.Lyric == "乐" && loaded.GetNote(3)!.Phonemes == "yE_r",
                    "Edit after reopening");
            }
            finally { copy.Close(); }

            var many = track.InsertPart(new VSMAbsTick(9600), new VSMRelTick(240 * 300), "batch")!;
            for (int i = 0; i < 300; i++)
                many.InsertNote(new VSMRelTick(i * 240), new VSMNoteEvent(240, 60, 64),
                    many.GetDefaultNoteExpression(), many.GetDefaultAiNoteExpression(), "la", "l a", true, Chinese);
            seq.Commit();
            Check(JobTools.ReplaceSyllable(seq, many.Notes, "你")
                && many.Notes.All(n => n.Lyric == "你" && n.Phonemes == "n i" && !n.IsProtected), "300 Hanzi");
            seq.Undo();
            Check(many.Notes.All(n => n.Lyric == "la" && !n.IsProtected), "Batch undo");
        }
        finally
        {
            seq.Close();
            temp.Delete(true);
        }
    }
}
