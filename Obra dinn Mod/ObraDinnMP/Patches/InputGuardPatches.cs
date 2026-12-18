using HarmonyLib;
using UnityEngine;
using ObraDinnMP.UI;

namespace ObraDinnMP.Patches
{
    [HarmonyPatch]
    public static class InputGuardPatches
    {
        private static bool OverlayOpen()
        {
            return LobbyOverlay.Instance != null && LobbyOverlay.Instance.IsOpen;
        }

        [HarmonyPatch(typeof(MouseLook), "Update")]
        [HarmonyPrefix]
        private static bool BlockMouseLookWhenOverlayOpen()
        {
            return !OverlayOpen();
        }

        [HarmonyPatch(typeof(RInput), nameof(RInput.UpdateMousePosition))]
        [HarmonyPrefix]
        private static bool BlockRInputMouseWhenOverlayOpen()
        {
            if (OverlayOpen())
            {
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
                return false;
            }
            return true;
        }

        [HarmonyPatch(typeof(RInput), "set_mode")]
        [HarmonyPostfix]
        private static void KeepCursorUnlockedOnModeChange()
        {
            if (OverlayOpen())
            {
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
            }
        }

        [HarmonyPatch(typeof(ScreenHelper), "Update")]
        [HarmonyPostfix]
        private static void KeepCursorVisibleInScreenHelper()
        {
            if (OverlayOpen())
            {
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
            }
        }

        [HarmonyPatch(typeof(CustomStandaloneInputModule), nameof(CustomStandaloneInputModule.Process))]
        [HarmonyPrefix]
        private static bool BlockGameUiInputWhenOverlayOpen()
        {
            return !OverlayOpen();
        }

        [HarmonyPatch(typeof(RInput), nameof(RInput.GetButton))]
        [HarmonyPrefix]
        private static bool BlockButtonsWhenOverlayOpen(ref bool __result)
        {
            if (OverlayOpen())
            {
                __result = false;
                return false;
            }
            return true;
        }

        [HarmonyPatch(typeof(RInput), nameof(RInput.GetButtonDown))]
        [HarmonyPrefix]
        private static bool BlockButtonDownWhenOverlayOpen(ref bool __result)
        {
            if (OverlayOpen())
            {
                __result = false;
                return false;
            }
            return true;
        }

        [HarmonyPatch(typeof(RInput), nameof(RInput.GetAxis))]
        [HarmonyPrefix]
        private static bool BlockAxisWhenOverlayOpen(ref float __result)
        {
            if (OverlayOpen())
            {
                __result = 0f;
                return false;
            }
            return true;
        }
    }
}
