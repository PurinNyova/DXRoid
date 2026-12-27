// SPDX-License-Identifier: GPL-3.0-only
// Minimal MelonMod with AquaMai's exact assembly attributes, used to isolate MelonLoader
// registration/boot on Android from AquaMai's own initialization (see docs/android-architecture.md).
using MelonLoader;

[assembly: MelonInfo(typeof(PortTestMod.TestMod), "PortTestMod", "1.0.0", "DXRoid")]
[assembly: MelonColor()]
[assembly: HarmonyDontPatchAll]
[assembly: MelonGame(null, null)]

namespace PortTestMod
{
    public sealed class TestMod : MelonMod
    {
        public override void OnEarlyInitializeMelon()
        {
            MelonLogger.Msg("[PortTestMod] OnEarlyInitializeMelon ok");
        }

        public override void OnInitializeMelon()
        {
            MelonLogger.Msg("[PortTestMod] OnInitializeMelon ok (HarmonyId=" + (HarmonyInstance == null ? "null" : HarmonyInstance.Id) + ")");
        }
    }
}
