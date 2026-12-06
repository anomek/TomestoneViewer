using FFXIVClientStructs.FFXIV.Client.Game.Group;
using FFXIVClientStructs.FFXIV.Client.UI.Info;

using NativeCharacter = FFXIVClientStructs.FFXIV.Client.Game.Character.Character;

namespace TomestoneViewer.PfRadar;

internal unsafe class ContentIdCollector(ContentIdCache cache)
{
    private readonly ContentIdCache cache = cache;

    internal void Collect()
    {
        foreach (var player in Service.ObjectTable.PlayerObjects)
        {
            var character = (NativeCharacter*)player.Address;
            this.cache.Put(character->ContentId, character->NameString, character->HomeWorld);
        }

        this.CollectGroup();
        this.CollectCrossRealm();
        this.CollectCommonList(&InfoProxyFriendList.Instance()->InfoProxyCommonList);
        this.CollectCommonList(&InfoProxyFreeCompanyMember.Instance()->InfoProxyCommonList);
    }

    private void CollectGroup()
    {
        var group = &GroupManager.Instance()->MainGroup;
        for (var i = 0; i < group->MemberCount; i++)
        {
            var member = group->GetPartyMemberByIndex(i);
            if (member != null)
            {
                this.cache.Put(member->ContentId, member->NameString, member->HomeWorld);
            }
        }

        for (var i = 0; i < 20; i++)
        {
            var member = group->GetAllianceMemberByIndex(i);
            if (member != null)
            {
                this.cache.Put(member->ContentId, member->NameString, member->HomeWorld);
            }
        }
    }

    private void CollectCrossRealm()
    {
        var crossRealm = InfoProxyCrossRealm.Instance();
        if (crossRealm == null || !crossRealm->IsInCrossRealmParty)
        {
            return;
        }

        foreach (ref var group in crossRealm->CrossRealmGroups)
        {
            for (var i = 0; i < group.GroupMemberCount; i++)
            {
                var member = group.GroupMembers[i];
                this.cache.Put(member.ContentId, member.NameString, (ushort)member.HomeWorld);
            }
        }
    }

    private void CollectCommonList(InfoProxyCommonList* list)
    {
        if (list == null)
        {
            return;
        }

        foreach (var entry in list->CharDataSpan)
        {
            this.cache.Put(entry.ContentId, entry.NameString, entry.HomeWorld);
        }
    }
}
