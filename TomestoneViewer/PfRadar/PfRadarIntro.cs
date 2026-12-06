using System.Numerics;

using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Windowing;

namespace TomestoneViewer.PfRadar;

// radar is off by default, so it's advertised next to party finder listings until enabled or dismissed
internal class PfRadarIntro : Window
{
    internal const float TextWidth = 380;

    internal const string HowItWorks =
        "A party finder listing already tells the game everyone's ID, but not who they are. The plugin works that out.\n"
        + "\n"
        + "First, it checks players you've come across before, remembered on your computer.\n"
        + "\n"
        + "For anyone it doesn't recognise, it opens their adventurer plate in the background to learn their name. "
        + "To the server this is the same request as opening a plate yourself from the menu, "
        + "and it's the only extra request the plugin sends.\n"
        + "\n"
        + "It does mean several plates of players who aren't anywhere near you can be opened within a few seconds, "
        + "which isn't something a player would normally do. The chance of this causing any trouble "
        + "for your account is very low, but it's worth knowing before you enable it.";

    private readonly PfRadarFeature pfRadar;

    private Page page = Page.Intro;

    internal PfRadarIntro(PfRadarFeature pfRadar)
        : base("PF Radar by Tomestone Viewer##TomestoneViewerPfRadarIntro")
    {
        this.pfRadar = pfRadar;

        this.Flags = ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoCollapse
            | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav;
        this.RespectCloseHotkey = false;
        this.ShowCloseButton = false;
        this.IsOpen = true;
    }

    private enum Page
    {
        Intro,
        HowItWorks,

        // confirmations stay until acknowledged, even when party finder is closed
        Enabled,
        Dismissed,
    }

    public override bool DrawConditions()
    {
        // radar overlay takes this spot once the reopened listing is read
        if (this.page == Page.Enabled && this.pfRadar.Listing != null)
        {
            this.page = Page.Intro;
        }

        if (this.page is Page.Enabled or Page.Dismissed)
        {
            return true;
        }

        var show = !Service.Configuration.PfRadarEnabled
            && !Service.Configuration.PfRadarIntroDismissed
            && Service.GameGui.GetAddonByName(PfRadarFeature.DetailAddonName).IsVisible;
        if (!show)
        {
            this.page = Page.Intro;
        }

        return show;
    }

    public override void PreDraw()
    {
        var addon = Service.GameGui.GetAddonByName(PfRadarFeature.DetailAddonName);
        if (addon.IsVisible)
        {
            PfRadarAnchor.SetNextWindowPos();
        }
        else
        {
            ImGuiHelpers.SetNextWindowPosRelativeMainViewport(ImGuiHelpers.MainViewport.Size / 2, ImGuiCond.None, new Vector2(0.5f));
        }
    }

    public override void Draw()
    {
        Service.Fonts.Default.Push();
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + (TextWidth * ImGuiHelpers.GlobalScale));

        switch (this.page)
        {
            case Page.Intro:
                ImGui.TextUnformatted("Tomestone Viewer now includes PF Radar.");
                ImGui.TextUnformatted("Check who's in the party and their prog point before you join.");
                ImGui.Spacing();
                this.DrawEnableButton();
                ImGui.SameLine();
                if (ImGui.Button("How does it work"))
                {
                    this.page = Page.HowItWorks;
                }

                ImGui.SameLine();
                this.DrawDontShowAgainButton();
                break;
            case Page.HowItWorks:
                ImGui.TextUnformatted(HowItWorks);
                ImGui.Spacing();
                this.DrawEnableButton();
                ImGui.SameLine();
                if (ImGui.Button("Back"))
                {
                    this.page = Page.Intro;
                }

                ImGui.SameLine();
                this.DrawDontShowAgainButton();
                break;
            case Page.Enabled:
                // hook only sees listings populated after enabling
                ImGui.TextUnformatted("PF Radar is enabled. Reopen the listing to see its members.");
                ImGui.Spacing();
                this.DrawOkButton();
                break;
            case Page.Dismissed:
                ImGui.TextUnformatted("You can always enable PF Radar in the configuration: /ts config");
                ImGui.Spacing();
                this.DrawOkButton();
                break;
        }

        ImGui.PopTextWrapPos();
        Service.Fonts.Default.Pop();
    }

    private void DrawEnableButton()
    {
        if (ImGui.Button("Enable"))
        {
            Service.Configuration.PfRadarEnabled = true;
            Service.Configuration.Save();
            this.pfRadar.ApplyConfiguration();
            this.page = Page.Enabled;
        }
    }

    private void DrawDontShowAgainButton()
    {
        if (ImGui.Button("Don't show again"))
        {
            Service.Configuration.PfRadarIntroDismissed = true;
            Service.Configuration.Save();
            this.page = Page.Dismissed;
        }
    }

    private void DrawOkButton()
    {
        if (ImGui.Button("Ok"))
        {
            this.page = Page.Intro;
        }
    }
}
