// Native Unity uGUI Facade for Beekeeper Studio SQLite Screen (replaces legacy IMGUI window).
// Zero IMGUI: delegates directly to NativeUI.NativeStudioHost (StudioScreenKind.Beekeeper, hotkey F7 / native 'SQL' HUD button).
using JavaFarmer.Plugin.NativeUI;

namespace JavaFarmer.Plugin.Sql
{
    public sealed class D1SqlStudioWindow
    {
        public static D1SqlStudioWindow Instance { get; } = new D1SqlStudioWindow();

        public bool Visible
        {
            get => NativeStudioHost.ActiveScreen == StudioScreenKind.Beekeeper;
            set
            {
                NativeStudioHost.EnsureCreated();
                if (value)
                    NativeStudioHost.OpenScreen(StudioScreenKind.Beekeeper);
                else if (NativeStudioHost.ActiveScreen == StudioScreenKind.Beekeeper)
                    NativeStudioHost.OpenScreen(StudioScreenKind.None);
            }
        }

        public static void EnsureCreated()
        {
            NativeStudioHost.EnsureCreated();
        }
    }
}
