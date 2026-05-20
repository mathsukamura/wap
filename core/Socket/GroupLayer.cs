using Wap.Core;
using Wap.Types;

namespace Wap.Socket;

public class GroupLayer
{
    private readonly WapSocket _socket;

    public GroupLayer(WapSocket socket)
    {
        _socket = socket;
    }

    public async Task<GroupMetadata> CreateGroupAsync(string subject, Jid[] participants)
    {
        var participantNodes = participants.Select(p => new BinaryNode
        {
            Tag = Tags.Participant,
            Attrs = new Dictionary<string, string> { [Global.Jid] = p.ToString() }
        }).ToArray();

        var node = new BinaryNode
        {
            Tag = Tags.Iq,
            Attrs = new Dictionary<string, string>
            {
                [Global.Id] = GenerateId(),
                [Global.To] = Global.ServerGroup,
                [Global.Type] = Global.TypeSet,
                [Global.Xmlns] = Global.XmlnsGroup
            },
            Content = new BinaryNodeList(
            [
                new BinaryNode
                {
                    Tag = Tags.Create,
                    Attrs = new Dictionary<string, string>
                    {
                        [Global.Subject] = subject,
                        [Global.Key] = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString()
                    },
                    Content = new BinaryNodeList(participantNodes)
                }
            ])
        };

        var result = await _socket.SendQueryAsync(node);
        return ParseGroupMetadata(result);
    }

    public async Task LeaveGroupAsync(Jid groupJid)
    {
        var node = new BinaryNode
        {
            Tag = Tags.Iq,
            Attrs = new Dictionary<string, string>
            {
                [Global.Id] = GenerateId(),
                [Global.To] = Global.ServerGroup,
                [Global.Type] = Global.TypeSet,
                [Global.Xmlns] = Global.XmlnsGroup
            },
            Content = new BinaryNodeList(
            [
                new BinaryNode
                {
                    Tag = Tags.Leave,
                    Content = new BinaryNodeList(
                    [
                        new BinaryNode
                        {
                            Tag = Tags.Group,
                            Attrs = new Dictionary<string, string> { [Global.Id] = groupJid.ToString() }
                        }
                    ])
                }
            ])
        };

        await _socket.SendQueryAsync(node);
    }

    public async Task<GroupMetadata> GetGroupMetadataAsync(Jid groupJid)
    {
        var node = new BinaryNode
        {
            Tag = Tags.Iq,
            Attrs = new Dictionary<string, string>
            {
                [Global.Id] = GenerateId(),
                [Global.To] = groupJid.ToString(),
                [Global.Type] = Global.TypeGet,
                [Global.Xmlns] = Global.XmlnsGroup
            },
            Content = new BinaryNodeList([new BinaryNode { Tag = Tags.Query, Attrs = new Dictionary<string, string> { [Global.Request] = "interactive" } }])
        };

        var result = await _socket.SendQueryAsync(node);
        return ParseGroupMetadata(result);
    }

    public async Task UpdateGroupSubjectAsync(Jid groupJid, string subject)
    {
        var node = new BinaryNode
        {
            Tag = Tags.Iq,
            Attrs = new Dictionary<string, string>
            {
                [Global.Id] = GenerateId(),
                [Global.To] = groupJid.ToString(),
                [Global.Type] = Global.TypeSet,
                [Global.Xmlns] = Global.XmlnsGroup
            },
            Content = new BinaryNodeList(
            [
                new BinaryNode
                {
                    Tag = Tags.Subject,
                    Content = new BinaryNodeString(subject)
                }
            ])
        };

        await _socket.SendQueryAsync(node);
    }

    public async Task UpdateGroupDescriptionAsync(Jid groupJid, string description)
    {
        var node = new BinaryNode
        {
            Tag = Tags.Iq,
            Attrs = new Dictionary<string, string>
            {
                [Global.Id] = GenerateId(),
                [Global.To] = groupJid.ToString(),
                [Global.Type] = Global.TypeSet,
                [Global.Xmlns] = Global.XmlnsGroup
            },
            Content = new BinaryNodeList(
            [
                new BinaryNode
                {
                    Tag = Tags.Description,
                    Attrs = new Dictionary<string, string>
                    {
                        [Global.Id] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString()
                    },
                    Content = new BinaryNodeString(description)
                }
            ])
        };

        await _socket.SendQueryAsync(node);
    }

    public Task AddParticipantsAsync(Jid groupJid, Jid[] participants) =>
        ModifyParticipants(groupJid, participants, "add");

    public Task RemoveParticipantsAsync(Jid groupJid, Jid[] participants) =>
        ModifyParticipants(groupJid, participants, "remove");

    public Task PromoteParticipantsAsync(Jid groupJid, Jid[] participants) =>
        ModifyParticipants(groupJid, participants, "promote");

    public Task DemoteParticipantsAsync(Jid groupJid, Jid[] participants) =>
        ModifyParticipants(groupJid, participants, "demote");

    public async Task<string> GetInviteCodeAsync(Jid groupJid)
    {
        var node = new BinaryNode
        {
            Tag = Tags.Iq,
            Attrs = new Dictionary<string, string>
            {
                [Global.Id] = GenerateId(),
                [Global.To] = groupJid.ToString(),
                [Global.Type] = Global.TypeGet,
                [Global.Xmlns] = Global.XmlnsGroup
            },
            Content = new BinaryNodeList([new BinaryNode { Tag = Tags.Invite }])
        };

        var result = await _socket.SendQueryAsync(node);
        return result.FindChild(Tags.Invite)?.GetAttr(Global.Code) ?? "";
    }

    public async Task RevokeInviteCodeAsync(Jid groupJid)
    {
        var node = new BinaryNode
        {
            Tag = Tags.Iq,
            Attrs = new Dictionary<string, string>
            {
                [Global.Id] = GenerateId(),
                [Global.To] = groupJid.ToString(),
                [Global.Type] = Global.TypeSet,
                [Global.Xmlns] = Global.XmlnsGroup
            },
            Content = new BinaryNodeList([new BinaryNode { Tag = Tags.Invite }])
        };

        await _socket.SendQueryAsync(node);
    }

    public async Task<GroupMetadata> JoinGroupViaInviteAsync(string inviteCode)
    {
        var node = new BinaryNode
        {
            Tag = Tags.Iq,
            Attrs = new Dictionary<string, string>
            {
                [Global.Id] = GenerateId(),
                [Global.To] = Global.ServerGroup,
                [Global.Type] = Global.TypeSet,
                [Global.Xmlns] = Global.XmlnsGroup
            },
            Content = new BinaryNodeList(
            [
                new BinaryNode
                {
                    Tag = Tags.Invite,
                    Attrs = new Dictionary<string, string> { [Global.Code] = inviteCode }
                }
            ])
        };

        var result = await _socket.SendQueryAsync(node);
        return ParseGroupMetadata(result);
    }

    public async Task UpdateGroupSettingsAsync(Jid groupJid, GroupSetting setting, bool value)
    {
        var settingTag = setting switch
        {
            GroupSetting.Announcement => "announcement",
            GroupSetting.Restricted => "locked",
            GroupSetting.EphemeralMessages => "ephemeral",
            _ => throw new ArgumentOutOfRangeException(nameof(setting))
        };

        var node = new BinaryNode
        {
            Tag = Tags.Iq,
            Attrs = new Dictionary<string, string>
            {
                [Global.Id] = GenerateId(),
                [Global.To] = groupJid.ToString(),
                [Global.Type] = Global.TypeSet,
                [Global.Xmlns] = Global.XmlnsGroup
            },
            Content = new BinaryNodeList(
            [
                new BinaryNode
                {
                    Tag = settingTag,
                    Attrs = value ? new Dictionary<string, string>() : new Dictionary<string, string> { [Global.Off] = "true" }
                }
            ])
        };

        await _socket.SendQueryAsync(node);
    }

    private async Task ModifyParticipants(Jid groupJid, Jid[] participants, string action)
    {
        var participantNodes = participants.Select(p => new BinaryNode
        {
            Tag = Tags.Participant,
            Attrs = new Dictionary<string, string> { [Global.Jid] = p.ToString() }
        }).ToArray();

        var node = new BinaryNode
        {
            Tag = Tags.Iq,
            Attrs = new Dictionary<string, string>
            {
                [Global.Id] = GenerateId(),
                [Global.To] = groupJid.ToString(),
                [Global.Type] = Global.TypeSet,
                [Global.Xmlns] = Global.XmlnsGroup
            },
            Content = new BinaryNodeList(
            [
                new BinaryNode
                {
                    Tag = action,
                    Content = new BinaryNodeList(participantNodes)
                }
            ])
        };

        await _socket.SendQueryAsync(node);
    }

    private static GroupMetadata ParseGroupMetadata(BinaryNode response)
    {
        var groupNode = response.FindChild(Tags.Group) ?? response;

        var participants = groupNode.FindChildren(Tags.Participant).Select(p => new GroupParticipant
        {
            Jid = Jid.Parse(p.GetAttr(Global.Jid) ?? ""),
            IsAdmin = p.GetAttr(Global.Type) is "admin" or "superadmin",
            IsSuperAdmin = p.GetAttr(Global.Type) == "superadmin"
        }).ToList();

        return new GroupMetadata
        {
            Id = Jid.Parse(groupNode.GetAttr(Global.Id) ?? groupNode.GetAttr(Global.Jid) ?? ""),
            Subject = groupNode.GetAttr(Global.Subject) ?? "",
            SubjectOwner = groupNode.GetAttr("s_o"),
            SubjectTimestamp = ParseTimestamp(groupNode.GetAttr("s_t")),
            Owner = groupNode.GetAttr("creator") != null ? Jid.Parse(groupNode.GetAttr("creator")!) : null,
            Description = groupNode.FindChild(Tags.Description)?.FindChild("body")?.ContentBytes != null
                ? System.Text.Encoding.UTF8.GetString(groupNode.FindChild(Tags.Description)!.FindChild("body")!.ContentBytes!)
                : null,
            Participants = participants,
            IsAnnounce = groupNode.FindChild("announcement") != null,
            IsRestricted = groupNode.FindChild("locked") != null
        };
    }

    private static DateTimeOffset? ParseTimestamp(string? ts) =>
        ts != null && long.TryParse(ts, out var epoch)
            ? DateTimeOffset.FromUnixTimeSeconds(epoch)
            : null;

    private static string GenerateId() =>
        $"{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds():X}"[..12];
}

public class GroupMetadata
{
    public required Jid Id { get; set; }
    public required string Subject { get; set; }
    public string? SubjectOwner { get; set; }
    public DateTimeOffset? SubjectTimestamp { get; set; }
    public Jid? Owner { get; set; }
    public string? Description { get; set; }
    public List<GroupParticipant> Participants { get; set; } = [];
    public bool IsAnnounce { get; set; }
    public bool IsRestricted { get; set; }
}

public class GroupParticipant
{
    public required Jid Jid { get; set; }
    public bool IsAdmin { get; set; }
    public bool IsSuperAdmin { get; set; }
}

public enum GroupSetting
{
    Announcement,
    Restricted,
    EphemeralMessages
}
