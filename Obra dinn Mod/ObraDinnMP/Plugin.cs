using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;

namespace ObraDinnMP
{
    [BepInPlugin(PluginGuid, PluginName, PluginVersion)]
    public class Plugin : BaseUnityPlugin
    {
        public const string PluginGuid = "com.obradinn.mp";
        public const string PluginName = "ObraDinnMP";
        public const string PluginVersion = "0.1.0";

        internal static ManualLogSource Log;
        internal static Plugin Instance;

        public static ConfigEntry<string> PlayerName;
        public static ConfigEntry<int> DefaultPort;
        public static ConfigEntry<string> LastHostIp;
        public static ConfigEntry<bool> ShowAvatars;
        public static ConfigEntry<bool> ShowNametags;
        public static ConfigEntry<bool> EnableClientScratchpad;
        public static ConfigEntry<bool> RunInBackground;

        private Harmony _harmony;

        private void Awake()
        {
            Instance = this;
            Log = Logger;

            PlayerName = Config.Bind("General", "PlayerName", "Inspector", "Display name shown to teammates.");
            DefaultPort = Config.Bind("Network", "DefaultPort", 7777, "TCP port used for hosting/joining.");
            LastHostIp = Config.Bind("Network", "LastHostIp", "127.0.0.1", "Last host IP or tunnel address joined.");
            ShowAvatars = Config.Bind("Visuals", "ShowAvatars", true, "Render 1-bit teammate avatars in-world.");
            ShowNametags = Config.Bind("Visuals", "ShowNametags", true, "Render floating nametags above teammates.");
            EnableClientScratchpad = Config.Bind("Book", "EnableClientScratchpad", true, "Allow clients to test deductions in a local unsaved scratchpad.");
            RunInBackground = Config.Bind("General", "RunInBackground", true, "Keep the game running while unfocused (useful for multiplayer and local multi-window testing).");

            _harmony = new Harmony(PluginGuid);
            _harmony.PatchAll();

            Net.NetworkManager.EnsureCreated();

            Log.LogInfo($"{PluginName} v{PluginVersion} initialized.");
        }

        private void OnDestroy()
        {
            _harmony?.UnpatchSelf();
        }
    }
}
