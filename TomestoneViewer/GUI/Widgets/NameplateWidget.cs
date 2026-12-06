using System;
using System.Numerics;

using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using TomestoneViewer.Character;

namespace TomestoneViewer.GUI.Widgets;

internal class NameplateWidget : IWidget
{
    // null hides the widget
    public JobId? JobId { get; set; }

    // null shows loading animation, name may arrive later than job
    public string? Name { get; set; }

    public string Id { get; set; } = string.Empty;

    public Action? Callback { get; set; }

    public float BaseLine { get; set; } = 0;

    public Vector2 Draw()
    {
        if (this.JobId == null)
        {
            return default;
        }

        var jobIcon = this.JobId.Icon;

        if (ImGui.Selectable($"##PartyListCharacterSelectable{this.Id}", false, ImGuiSelectableFlags.None, new Vector2(0, jobIcon.Size)))
        {
            this.Callback?.Invoke();
        }

        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(0, 0));
        ImGui.SameLine();
        jobIcon.Draw();
        ImGui.PopStyleVar();

        ImGui.SameLine();
        this.BaseLine = (jobIcon.Size + Util.XHeight()) / 2;
        Util.ApplyBaseline(this.BaseLine);
        if (this.Name == null)
        {
            ImGui.TextUnformatted(" ");
            ImGui.SameLine();
            ImGui.PushFont(UiBuilder.IconFont);
            Util.Rotate(() => ImGui.TextColored(new Vector4(.8f, .8f, .8f, 1), FontAwesomeIcon.CircleNotch.ToIconString()));
            ImGui.PopFont();
        }
        else
        {
            ImGui.Text($" {this.Name}");
        }

        ImGui.SameLine();
        ImGuiHelpers.ScaledDummy(50, 1);

        // FIXME: at some point we may need real value
        return default;
    }

    public float GetMinWidth()
    {
        float size = 0;
        size += this.JobId?.Icon.Size ?? 0;
        size += this.Name != null ? ImGui.CalcTextSize(this.Name).X : 0;
        size += 30 * ImGuiHelpers.GlobalScale;
        return size;
    }
}
