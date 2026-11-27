// Native Unity uGUI Facade for RStudio Workbench Screen (replaces legacy IMGUI window).
// Zero IMGUI: delegates directly to NativeUI.NativeStudioHost (StudioScreenKind.RStudio, hotkey F8 / native 'R' HUD button).
using JavaFarmer.Plugin.NativeUI;

namespace JavaFarmer.Plugin.RStudio
{
    public sealed class RStudioFloatingWindow
    {
        public static RStudioFloatingWindow Instance { get; } = new RStudioFloatingWindow();

        public bool Visible
        {
            get => NativeStudioHost.ActiveScreen == StudioScreenKind.RStudio;
            set
            {
                NativeStudioHost.EnsureCreated();
                if (value)
                    NativeStudioHost.OpenScreen(StudioScreenKind.RStudio);
                else if (NativeStudioHost.ActiveScreen == StudioScreenKind.RStudio)
                    NativeStudioHost.OpenScreen(StudioScreenKind.None);
            }
        }

        public static void EnsureCreated()
        {
            NativeStudioHost.EnsureCreated();
        }
    }
}
