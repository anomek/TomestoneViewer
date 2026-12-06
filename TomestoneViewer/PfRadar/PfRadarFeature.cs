using System;

using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Game.Gui.PartyFinder.Types;
using Dalamud.Hooking;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using TomestoneViewer.Character;
using TomestoneViewer.Character.Client.TomestoneClient;
using TomestoneViewer.External;

namespace TomestoneViewer.PfRadar;

// detail window shows one listing for its whole life, data comes from the call that populates it
public sealed unsafe class PfRadarFeature : IDisposable
{
    internal const string DetailAddonName = "LookingForGroupDetail";

    private static readonly TimeSpan CollectInterval = TimeSpan.FromSeconds(5);

    private readonly CharDataFactory charDataFactory;
    private readonly ITomestoneClient tomestoneClient;
    private readonly PlayerTrackInterface playerTrackInterface;
    private readonly string cachePath;
    private readonly PfSlots slots = new();

    private ContentIdCache? cache;
    private ContentIdCollector? collector;
    private CharaCardResolver? charaCardResolver;
    private MemberResolver? memberResolver;
    private NameResolver? nameResolver;
    private Hook<AgentLookingForGroup.Delegates.PopulateListingData>? populateListingHook;

    // game may populate listing before detail window is set up
    private AgentLookingForGroup.Detailed? populatedListing;

    private bool enabled;
    private DateTime lastCollect = DateTime.MinValue;

    internal PfRadarFeature(CharDataFactory charDataFactory, ITomestoneClient tomestoneClient, PlayerTrackInterface playerTrackInterface, string cachePath)
    {
        this.charDataFactory = charDataFactory;
        this.tomestoneClient = tomestoneClient;
        this.playerTrackInterface = playerTrackInterface;
        this.cachePath = cachePath;
    }

    internal PfListing? Listing { get; private set; }

    public void Dispose()
    {
        this.Disable();
    }

    public void ApplyConfiguration()
    {
        if (Service.Configuration.PfRadarEnabled)
        {
            this.Enable();
        }
        else
        {
            this.Disable();
        }
    }

    private void Enable()
    {
        if (this.enabled)
        {
            return;
        }

        this.cache ??= new ContentIdCache(this.cachePath);
        this.collector ??= new ContentIdCollector(this.cache);
        this.charaCardResolver = new CharaCardResolver(this.cache);
        this.memberResolver = new MemberResolver(this.cache, this.charaCardResolver, this.tomestoneClient);
        this.nameResolver = new NameResolver();
        this.populateListingHook = Service.GameInteropProvider.HookFromAddress<AgentLookingForGroup.Delegates.PopulateListingData>(
            AgentLookingForGroup.Addresses.PopulateListingData.Value,
            this.OnPopulateListing);
        this.populateListingHook.Enable();

        Service.Framework.Update += this.OnFrameworkUpdate;
        Service.PartyFinderGui.ReceiveListing += this.OnReceiveListing;
        Service.AddonLifecycle.RegisterListener(AddonEvent.PostSetup, DetailAddonName, this.OnDetailOpen);
        Service.AddonLifecycle.RegisterListener(AddonEvent.PreFinalize, DetailAddonName, this.OnDetailClose);
        this.enabled = true;
    }

    private void Disable()
    {
        if (!this.enabled)
        {
            return;
        }

        Service.Framework.Update -= this.OnFrameworkUpdate;
        Service.PartyFinderGui.ReceiveListing -= this.OnReceiveListing;
        Service.AddonLifecycle.UnregisterListener(AddonEvent.PostSetup, DetailAddonName, this.OnDetailOpen);
        Service.AddonLifecycle.UnregisterListener(AddonEvent.PreFinalize, DetailAddonName, this.OnDetailClose);
        this.populateListingHook?.Dispose();
        this.populateListingHook = null;
        if (Service.GameGui.GetAddonByName(DetailAddonName).IsVisible)
        {
            this.slots.RestoreIcons();
        }

        this.CloseListing();
        this.charaCardResolver?.Dispose();
        this.charaCardResolver = null;
        this.nameResolver?.Dispose();
        this.nameResolver = null;
        this.memberResolver = null;
        this.cache?.SaveIfDirty();
        this.enabled = false;
    }

    private void OnPopulateListing(AgentLookingForGroup* agent, AgentLookingForGroup.Detailed* listingData)
    {
        this.populateListingHook!.Original(agent, listingData);
        try
        {
            if (listingData != null)
            {
                this.populatedListing = *listingData;
                if (!Service.GameGui.GetAddonByName(DetailAddonName).IsNull)
                {
                    this.OpenListing();
                }
            }
        }
        catch (Exception ex)
        {
            Service.PluginLog.Error(ex, "Failed to read party finder listing");
        }
    }

    // browsing the list reveals every leader's identity
    private void OnReceiveListing(IPartyFinderListing listing, IPartyFinderListingEventArgs args)
    {
        this.cache?.Put(listing.ContentId, listing.Name.TextValue, (ushort)listing.HomeWorld.RowId);
    }

    private void OnDetailOpen(AddonEvent type, AddonArgs args)
    {
        this.OpenListing();
    }

    private void OnDetailClose(AddonEvent type, AddonArgs args)
    {
        this.populatedListing = null;
        this.CloseListing();
    }

    private void OpenListing()
    {
        if (this.populatedListing is not { ListingId: not 0 } listing || this.Listing?.ListingId == listing.ListingId)
        {
            return;
        }

        Service.PluginLog.Info($"PF Radar: listing {listing.ListingId:X} read");
        this.cache!.Put(listing.LeaderContentId, listing.LeaderString, listing.HomeWorld);
        this.CloseListing();
        this.Listing = new PfListing(&listing, this.charDataFactory, this.memberResolver!, this.nameResolver!, this.playerTrackInterface);

        // game fills slot nodes while populating, before this runs
        var addon = Service.GameGui.GetAddonByName(DetailAddonName);
        if (!addon.IsNull && !Service.Configuration.StreamerMode)
        {
            this.slots.ShowJobIcons((AtkUnitBase*)addon.Address, this.Listing);
        }
    }

    private void OnFrameworkUpdate(IFramework framework)
    {
        var now = DateTime.Now;
        if (now - this.lastCollect > CollectInterval)
        {
            this.lastCollect = now;
            this.collector?.Collect();
            this.cache?.SaveIfDirty();
        }

        this.nameResolver?.Tick();
        var addon = Service.GameGui.GetAddonByName(DetailAddonName);

        // streamer mode keeps native gui untouched, imgui windows can be kept off stream
        if (this.Listing == null || !addon.IsVisible)
        {
            return;
        }

        if (Service.Configuration.StreamerMode)
        {
            this.slots.RestoreIcons();
        }
        else
        {
            this.slots.ReplaceGameTooltip((AtkUnitBase*)addon.Address, this.Listing);
        }
    }

    private void CloseListing()
    {
        this.slots.Clear();
        this.Listing?.Dispose();
        this.Listing = null;
    }
}
