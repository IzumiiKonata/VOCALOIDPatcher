using System.Text.Json;
using ChordAnalysis;
using VOCALOIDPatcher.Jobs;

var request = JsonSerializer.Deserialize<AnalysisRequest>(Console.OpenStandardInput())
    ?? throw new InvalidDataException();
var result = BackingAnalysis.Read(request.Audio, request.Bars, default,
    (mono, rate, origin) => Chordino.Transcribe(mono, rate, origin, request.Bars));
Console.Write(JsonSerializer.Serialize(result));
