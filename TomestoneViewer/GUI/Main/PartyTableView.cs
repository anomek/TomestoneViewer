using System.Collections.Generic;
using System.Numerics;

using Dalamud.Bindings.ImGui;
using TomestoneViewer.Character;
using TomestoneViewer.Character.Encounter;
using TomestoneViewer.Controller;
using TomestoneViewer.GUI.Widgets;

namespace TomestoneViewer.GUI.Main;

internal class PartyTableView : IWidget, Tabular.ITabularData
{
    private readonly WindowsController mainWindowController;

    private readonly Tabular table;

    private readonly Tooltiped roleClearsHeader = CreateRoleClearsHeader();

    private readonly Tooltiped totalClearsHeader = CreateTotalClearsHeader();

    private List<Row> rows = [];

    public PartyTableView(WindowsController mainWindowController)
    {
        this.mainWindowController = mainWindowController;
        this.table = new Tabular(4)
        {
            Name = "MainWindowTablePartyView",
            TableFlags = ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.SizingFixedFit,
            CellPadding = new Vector2(0, 0),
            ItemSpacing = new Vector2(2, 0),
            Data = this,
        };
        this.table.Columns[0].SetStretch("nameplate");
        this.table.Columns[1].SetFixed("player track");
        this.table.Columns[2].SetFixed("status on role");
        this.table.Columns[3].SetFixed("status total");

        for (int i = 0; i < 8; i++)
        {
            this.rows.Add(new Row(this.mainWindowController));
        }
    }

    public Vector2 Draw()
    {
        // when FFLogs is disabled "status on role" column has no widgets, so as a fixed column it collapses to zero width
        var members = Service.CharDataManager.PartyMembers;
        var location = Service.CharDataManager.CurrentEncounter;
        for (int i = 0; i < this.rows.Count; i++)
        {
            this.rows[i].Update(i < members.Count ? members[i] : null, location);
        }

        return this.table.Draw();
    }

    public IWidget? Get(int row, int column)
    {
        if (row == 0)
        {
            if (!Service.Configuration.FFLogsEnabled)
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
        else if (row > this.rows.Count)
        {
            return null;
        }
        else
        {
            return this.rows[row - 1].Get(column);
        }
    }

    public int GetRowCount()
    {
        return Service.CharDataManager.PartyMembers.Count + 2;
    }

    public float GetMinWidth()
    {
        return 0;
    }

    public bool HasSeparatorBeforeRow(int row)
    {
        return row > 0;
    }

    // shared with pf radar so both tables explain their columns the same way
    internal static Tooltiped CreateRoleClearsHeader() => CreateClearsHeader("<icon(82)><icon(83)><icon(84)>", "On Selected Role");

    internal static Tooltiped CreateTotalClearsHeader() => CreateClearsHeader("<icon(87)>", "On Any Role");

    private static Tooltiped CreateClearsHeader(string icons, string scope)
    {
        return new()
        {
            Main = new TextWidget()
            {
                Text = icons,
                Font = () => Service.Fonts.DefaultSmaller,
                Align = TextWidget.AlignType.Right,
                CompileSeString = true,
            },
            Tooltip = new TextWidget()
            {
                Font = () => Service.Fonts.TooltipDescription,
                Text = $"Last Cleared\xe031 Clears Total<icon(117)>\n{scope}",
                CompileSeString = true,
            },
        };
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

        private CharData? charData;

        public Row(WindowsController mainWindowController)
        {
            this.nameplate.Callback = () => mainWindowController.OpenCharacter(CharSelector.SelectById(this.charData?.CharId));
        }

        public void Update(CharData? charData, Location location)
        {
            this.charData = charData;
            this.nameplate.JobId = charData?.JobId;
            this.nameplate.Name = charData?.CharId.FullName;
            this.nameplate.Id = charData?.CharId.ToString() ?? string.Empty;
            this.roleClears.EncounterData = charData?.EncounterData[Service.CharDataManager.CurrentEncounter];
            this.roleClears.CharData = charData;
            this.roleClears.BaseLine = this.nameplate.BaseLine;
            this.totalClears.EncounterData = charData?.EncounterData[Service.CharDataManager.CurrentEncounter];
            this.totalClears.CharData = charData;
            this.totalClears.BaseLine = this.nameplate.BaseLine;
            this.playerTrack.AltOf = charData?.MainCharacterId;
            this.playerTrack.Note = charData?.PlayerTrackComment;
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
