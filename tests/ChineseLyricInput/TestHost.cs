namespace VOCALOIDPatcher.Config
{
    internal static class Settings
    {
        public static bool ChineseLyricInput { get; set; } = true;
        public static void DisableFeature(string key) => throw new InvalidOperationException(key);
    }
}

namespace VOCALOIDPatcher.Translation
{
    internal static class TranslationManager
    {
        public static string Tr(string key, params object?[] args) => key + " " + string.Join(" ", args);
    }
}

namespace VOCALOIDPatcher.Patch.Patches
{
    internal static class ShowOtherTracksNotesPatch
    {
        public static void RefreshPianoroll() { }
    }
}
