using System;
using System.Collections.Generic;
using System.Linq;

using FFXIVClientStructs.FFXIV.Component.GUI;

namespace TomestoneViewer.PfRadar;

// node events never fire on slots, so game's own tooltip is replaced right after it shows
internal unsafe class PfSlots
{
    // node ids inside slot component, found by dumping the addon
    private const uint JobIconNodeId = 6;
    private const uint RoleGlyphNodeId = 8;
    private const uint MiniIconNodeId = 3;

    // same icon set game uses for slots restricted to one job
    private const uint JobIconBase = 62000;
    private const float MiniIconSize = 20;

    private readonly Dictionary<nint, Func<string?>> tooltipTargets = [];
    private readonly List<Action> restoreIcons = [];

    private List<nint> slotNodes = [];
    private bool mapped;
    private nint lastTooltipTarget;

    internal void ReplaceGameTooltip(AtkUnitBase* addon, PfListing listing)
    {
        var manager = &AtkStage.Instance()->TooltipManager;
        var target = (nint)manager->TargetNode;
        if (target == this.lastTooltipTarget)
        {
            return;
        }

        this.lastTooltipTarget = target;
        if (target == 0)
        {
            return;
        }

        // slots are fully drawn by the time player hovers them
        if (!this.mapped)
        {
            this.Map(addon, listing);
        }

        Service.PluginLog.Info($"PF Radar: tooltip target node {((AtkResNode*)target)->NodeId} mapped={this.tooltipTargets.ContainsKey(target)}");
        if (this.tooltipTargets.TryGetValue(target, out var text) && text() is { } tooltip)
        {
            manager->ShowTooltip(addon->Id, (AtkResNode*)target, tooltip);
        }
    }

    // game shows allowed role for slots open to several jobs, member's job is shown instead and role moves to the mini icon
    internal void ShowJobIcons(AtkUnitBase* addon, PfListing listing)
    {
        if (!this.mapped)
        {
            this.Map(addon, listing);
        }

        if (this.restoreIcons.Count > 0)
        {
            return;
        }

        foreach (var (slot, member) in listing.Slots)
        {
            if (slot < this.slotNodes.Count && member.JobId.Id != 0)
            {
                this.ShowJobIcon((AtkComponentNode*)this.slotNodes[slot], member.JobId.Id);
            }
        }
    }

    // only valid while the same window is open, game frees nodes on close
    internal void RestoreIcons()
    {
        this.restoreIcons.ForEach(restore => restore());
        this.restoreIcons.Clear();
    }

    internal void Clear()
    {
        this.tooltipTargets.Clear();
        this.restoreIcons.Clear();
        this.slotNodes = [];
        this.mapped = false;
        this.lastTooltipTarget = 0;
    }

    private void ShowJobIcon(AtkComponentNode* slot, uint jobId)
    {
        var manager = &slot->Component->UldManager;
        var jobIcon = (AtkImageNode*)manager->SearchNodeById(JobIconNodeId);
        var roleGlyph = (AtkImageNode*)manager->SearchNodeById(RoleGlyphNodeId);
        var miniIcon = (AtkImageNode*)manager->SearchNodeById(MiniIconNodeId);
        if (jobIcon == null || roleGlyph == null || miniIcon == null || jobIcon->IsVisible() || !roleGlyph->IsVisible()
            || miniIcon->PartsList == null || roleGlyph->PartId >= miniIcon->PartsList->PartCount)
        {
            return;
        }

        var miniPartId = miniIcon->PartId;
        var miniWidth = miniIcon->Width;
        var miniHeight = miniIcon->Height;
        var miniScaleX = miniIcon->ScaleX;
        var miniScaleY = miniIcon->ScaleY;

        jobIcon->LoadIconTexture(JobIconBase + jobId, 0);
        jobIcon->ToggleVisibility(true);
        roleGlyph->ToggleVisibility(false);

        // role glyph part is bigger than mini icon, scaling works whether part is stretched to node or drawn at its own size
        var rolePart = miniIcon->PartsList->Parts[roleGlyph->PartId];
        miniIcon->PartId = roleGlyph->PartId;
        miniIcon->SetWidth(rolePart.Width);
        miniIcon->SetHeight(rolePart.Height);
        miniIcon->SetScale(MiniIconSize / rolePart.Width, MiniIconSize / rolePart.Height);

        this.restoreIcons.Add(() =>
        {
            jobIcon->ToggleVisibility(false);
            roleGlyph->ToggleVisibility(true);
            miniIcon->PartId = miniPartId;
            miniIcon->SetWidth(miniWidth);
            miniIcon->SetHeight(miniHeight);
            miniIcon->SetScale(miniScaleX, miniScaleY);
        });
    }

    private void Map(AtkUnitBase* addon, PfListing listing)
    {
        // slot node ids are unknown, slots are the only group of identical components with icons, one per slot
        var components = new List<nint>();
        CollectIconComponents(&addon->UldManager, components);
        var groups = components.GroupBy(component => (int)((AtkResNode*)component)->Type).ToList();
        var slots = groups.FirstOrDefault(group => group.Count() == listing.TotalSlots);
        if (slots == null)
        {
            Service.PluginLog.Info($"PF Radar: no slot group for {listing.TotalSlots} slots, groups {string.Join(',', groups.Select(group => $"{group.Key}x{group.Count()}"))}");
            return;
        }

        this.slotNodes = slots
            .OrderBy(slot => (int)((AtkResNode*)slot)->ScreenY)
            .ThenBy(slot => (int)((AtkResNode*)slot)->ScreenX)
            .ToList();

        foreach (var (slot, member) in listing.Slots)
        {
            this.MapTooltipTargets((AtkComponentNode*)this.slotNodes[slot], member.Tooltip);
        }

        this.mapped = true;
        Service.PluginLog.Info($"PF Radar: mapped {this.slotNodes.Count} slots of component type {slots.Key}");
    }

    // game's tooltip targets a node inside the slot component, not necessarily the icon
    private void MapTooltipTargets(AtkComponentNode* slot, Func<string?> text)
    {
        this.tooltipTargets[(nint)slot] = text;
        var manager = &slot->Component->UldManager;
        for (var i = 0; i < manager->NodeListCount; i++)
        {
            if (manager->NodeList[i] != null)
            {
                this.tooltipTargets[(nint)manager->NodeList[i]] = text;
            }
        }
    }

    private static void CollectIconComponents(AtkUldManager* manager, List<nint> components)
    {
        for (var i = 0; i < manager->NodeListCount; i++)
        {
            var node = manager->NodeList[i];
            if (node == null || (int)node->Type < 1000 || !IsVisible(node))
            {
                continue;
            }

            var component = ((AtkComponentNode*)node)->Component;
            if (component == null)
            {
                continue;
            }

            if (HasIconImage(&component->UldManager))
            {
                components.Add((nint)node);
            }

            CollectIconComponents(&component->UldManager, components);
        }
    }

    private static bool HasIconImage(AtkUldManager* manager)
    {
        for (var i = 0; i < manager->NodeListCount; i++)
        {
            var node = manager->NodeList[i];
            if (node != null && node->Type == NodeType.Image && IconId((AtkImageNode*)node) != 0)
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsVisible(AtkResNode* node)
    {
        for (; node != null; node = node->ParentNode)
        {
            if (!node->IsVisible())
            {
                return false;
            }
        }

        return true;
    }

    private static uint IconId(AtkImageNode* node)
    {
        var parts = node->PartsList;
        if (parts == null || node->PartId >= parts->PartCount)
        {
            return 0;
        }

        var asset = parts->Parts[node->PartId].UldAsset;
        if (asset == null || asset->AtkTexture.TextureType != TextureType.Resource || asset->AtkTexture.Resource == null)
        {
            return 0;
        }

        return asset->AtkTexture.Resource->IconId;
    }
}
