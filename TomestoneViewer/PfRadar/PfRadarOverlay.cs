using System.Collections.Generic;
using System.Numerics;

using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;
using TomestoneViewer.Character;
using TomestoneViewer.Character.Encounter;
using TomestoneViewer.Controller;
using TomestoneViewer.GUI.Main;
using TomestoneViewer.GUI.Widgets;

namespace TomestoneViewer.PfRadar;

internal class PfRadarOverlay : Window, Tabular.ITabularData
{
    private const int MaxMembers = 48;

    private readonly PfRadarFeature pfRadar;
    private readonly Tabular table;
    private readonly List<Row> rows = [];
    private readonly Tooltiped roleClearsHeader = PartyTableView.CreateRoleClearsHeader();
    private readonly Tooltiped totalClearsHeader = PartyTableView.CreateTotalClearsHeader();

    internal PfRadarOverlay(PfRadarFeature pfRadar, WindowsController windowsController)
        : base("PF Radar##TomestoneViewerPfRadarOverlay")
    {
        this.pfRadar = pfRadar;

        this.Flags = ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoCollapse
            | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav;
        this.RespectCloseHotkey = false;
        this.ShowCloseButton = false;
        this.IsOpen = true;

        this.table = new Tabular(4)
        {
            Name = "PfRadarMembers",
            TableFlags = ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.SizingFixedFit,
            CellPadding = new Vector2(0, 0),
            ItemSpacing = new Vector2(2, 0),
            Data = this,
        };
        this.table.Columns[0].SetStretch("nameplate");
        this.table.Columns[1].SetFixed("player track");
        this.table.Columns[2].SetFixed("status on role");
        this.table.Columns[3].SetFixed("status total");

        for (var i = 0; i < MaxMembers; i++)
        {
            this.rows.Add(new Row(windowsController));
        }
    }

    public override bool DrawConditions()
    {
        return this.pfRadar.Listing != null
            && Service.GameGui.GetAddonByName(PfRadarFeature.DetailAddonName).IsVisible;
    }

    public override void PreDraw()
    {
        PfRadarAnchor.SetNextWindowPos();
    }

    public override void Draw()
    {
        var listing = this.pfRadar.Listing;
        if (listing == null)
        {
            return;
        }

        Service.Fonts.Default.Push();
        ImGui.TextUnformatted(listing.Location?.DisplayName ?? listing.DutyName);
        if (listing.Location != null)
        {
            ImGui.SameLine();
            if (ImGui.SmallButton("Check all"))
            {
                listing.CheckAll();
            }
        }

        for (var i = 0; i < this.rows.Count; i++)
        {
            this.rows[i].Update(i < listing.Members.Count ? listing.Members[i] : null, listing.Location);
        }

        this.table.Draw();
        Service.Fonts.Default.Pop();
    }

    // header row, members, then an empty row closing the table with a separator
    public int GetRowCount()
    {
        var members = this.pfRadar.Listing?.Members.Count ?? 0;
        return members == 0 ? 0 : members + 2;
    }

    public IWidget? Get(int row, int column)
    {
        if (row == 0)
        {
            // columns stay empty until logs are requested
            if (!Service.Configuration.FFLogsEnabled || this.pfRadar.Listing?.LogsRequested != true)
            {
                return null;
            }

            return column switch
            {
                2 => this.roleClearsHeader,
                3 => this.totalClearsHeader,
                _ => null,
            };
        }

        return row > this.rows.Count ? null : this.rows[row - 1].Get(column);
    }

    public bool HasSeparatorBeforeRow(int row)
    {
        return row > 0;
    }

    private class Row
    {
        private readonly NameplateWidget nameplate = new();
        private readonly PlayerTrackWidget playerTrack = new();
        private readonly EncounterStatusView roleClears = new()
        {
            Total = false,
        };

        private readonly EncounterStatusView totalClears = new()
        {
            Total = true,
        };

        private PfMember? member;

        public Row(WindowsController windowsController)
        {
            this.nameplate.Callback = () =>
            {
                if (this.member?.CharId != null)
                {
                    windowsController.OpenCharacter(CharSelector.SelectById(this.member.CharId));
                }
            };
        }

        public void Update(PfMember? member, Location? location)
        {
            this.member = member;
            this.nameplate.JobId = member?.JobId;
            this.nameplate.Name = member?.Name;
            this.nameplate.Error = member?.ResolveError;
            this.nameplate.Id = member?.ContentId.ToString() ?? string.Empty;
            this.playerTrack.AltOf = member?.CharData?.MainCharacterId;
            this.playerTrack.Note = member?.Note;

            var encounterData = location == null ? null : member?.CharData?.EncounterData[location];
            this.roleClears.CharData = member?.CharData;
            this.roleClears.EncounterData = encounterData;
            this.roleClears.BaseLine = this.nameplate.BaseLine;
            this.totalClears.CharData = member?.CharData;
            this.totalClears.EncounterData = encounterData;
            this.totalClears.BaseLine = this.nameplate.BaseLine;
        }

        public IWidget? Get(int column)
        {
            return column switch
            {
                0 => this.nameplate,
                1 => this.playerTrack,
                2 => Service.Configuration.FFLogsEnabled ? this.roleClears : null,
                3 => this.totalClears,
                _ => null,
            };
        }
    }
}
