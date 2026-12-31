using System;
using HarmonyLib;

namespace VOCALOIDPatcher.Patch.Patches;

public static class VstPluginPatch
{
    [CLSCompliant(false)]
    public static void ApplyPatches(Harmony harmony)
    {
        // VOCALOID7Plugin 7.0.1.1 uses VST7. Older hosts used VST.
        var controller = AccessTools.TypeByName("Yamaha.VOCALOID.VST7.VSTPluginController")
            ?? AccessTools.TypeByName("Yamaha.VOCALOID.VST.VSTPluginController");
        if (controller != null)
            new VstPluginControllerSetActivePatch(controller).Apply(harmony);
    }

    private class VstPluginControllerSetActivePatch(Type controller) : PatchBase
    {
        private static bool Triggered;
        public override string PatchName => "VSTPluginControllerSetActivePatch";
        public override Type TargetClass => controller;
        public override string TargetMethodName => "ShowMainWindow";

        [HarmonyPrefix]
        private static bool Prefix(object __instance)
        {
            if (Triggered)
                return true;

            Triggered = true;

            Patcher.PostInject();
            return true;
        }
    }
}
