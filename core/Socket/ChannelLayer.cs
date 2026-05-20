using System.Text;
using Wap.Core;
using Wap.Types;

namespace Wap.Socket;

public class ChannelLayer
{
    private readonly WapSocket _socket;

    public ChannelLayer(WapSocket socket)
    {
        _socket = socket;
    }

    public async Task<NewsletterMetadata> CreateNewsletterAsync(string name, string? description = null)
    {
        var children = new List<BinaryNode>
        {
            new() { Tag = Tags.Name, Content = new BinaryNodeString(name) }
        };

        if (description != null)
            children.Add(new BinaryNode { Tag = Tags.Description, Content = new BinaryNodeString(description) });

        var node = BuildIq(Global.TypeSet, Global.ServerNewsletter, Global.XmlnsNewsletter,
            new BinaryNode
            {
                Tag = Tags.Create,
                Content = new BinaryNodeList(children.ToArray())
            });

        var result = await _socket.SendQueryAsync(node);
        return ParseNewsletterMetadata(result);
    }

    public async Task<NewsletterMetadata> GetNewsletterMetadataAsync(Jid newsletterJid)
    {
        var node = BuildIq(Global.TypeGet, newsletterJid.ToString(), Global.XmlnsNewsletter,
            new BinaryNode
            {
                Tag = Global.Query,
                Attrs = new Dictionary<string, string> { [Global.Type] = "full" }
            });

        var result = await _socket.SendQueryAsync(node);
        return ParseNewsletterMetadata(result);
    }

    public async Task<NewsletterMetadata[]> GetSubscribedNewslettersAsync()
    {
        var node = BuildIq(Global.TypeGet, Global.ServerNewsletter, Global.XmlnsNewsletter,
            new BinaryNode { Tag = Tags.Subscribed });

        var result = await _socket.SendQueryAsync(node);
        return result.FindChild(Tags.Subscribed)?.FindChildren("newsletter")
            .Select(ParseNewsletterFromNode).ToArray() ?? [];
    }

    public async Task SubscribeNewsletterAsync(Jid newsletterJid)
    {
        var node = BuildIq(Global.TypeSet, newsletterJid.ToString(), Global.XmlnsNewsletter,
            new BinaryNode { Tag = Tags.Subscribe });

        await _socket.SendQueryAsync(node);
    }

    public async Task UnsubscribeNewsletterAsync(Jid newsletterJid)
    {
        var node = BuildIq(Global.TypeSet, newsletterJid.ToString(), Global.XmlnsNewsletter,
            new BinaryNode { Tag = Tags.Unsubscribe });

        await _socket.SendQueryAsync(node);
    }

    public async Task MuteNewsletterAsync(Jid newsletterJid, bool mute = true)
    {
        var node = BuildIq(Global.TypeSet, newsletterJid.ToString(), Global.XmlnsNewsletter,
            new BinaryNode
            {
                Tag = mute ? Tags.Mute : "unmute"
            });

        await _socket.SendQueryAsync(node);
    }

    public async Task UpdateNewsletterNameAsync(Jid newsletterJid, string name)
    {
        var node = BuildIq(Global.TypeSet, newsletterJid.ToString(), Global.XmlnsNewsletter,
            new BinaryNode
            {
                Tag = Global.Name,
                Content = new BinaryNodeString(name)
            });

        await _socket.SendQueryAsync(node);
    }

    public async Task UpdateNewsletterDescriptionAsync(Jid newsletterJid, string description)
    {
        var node = BuildIq(Global.TypeSet, newsletterJid.ToString(), Global.XmlnsNewsletter,
            new BinaryNode
            {
                Tag = Tags.Description,
                Content = new BinaryNodeString(description)
            });

        await _socket.SendQueryAsync(node);
    }

    public async Task<NewsletterMetadata[]> SearchNewslettersAsync(string query, int limit = 50)
    {
        var node = BuildIq(Global.TypeGet, Global.ServerNewsletter, Global.XmlnsNewsletter,
            new BinaryNode
            {
                Tag = Tags.Search,
                Attrs = new Dictionary<string, string>
                {
                    [Global.Query] = query,
                    [Global.Limit] = limit.ToString()
                }
            });

        var result = await _socket.SendQueryAsync(node);
        return result.FindChild(Tags.Search)?.FindChildren("newsletter")
            .Select(ParseNewsletterFromNode).ToArray() ?? [];
    }

    public async Task<CommunityMetadata> CreateCommunityAsync(string name, string? description = null)
    {
        var children = new List<BinaryNode>
        {
            new()
            {
                Tag = Tags.Create,
                Attrs = new Dictionary<string, string>
                {
                    [Global.Subject] = name,
                    [Global.Key] = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString()
                }
            }
        };

        if (description != null)
        {
            children.Add(new BinaryNode
            {
                Tag = Tags.Description,
                Content = new BinaryNodeString(description)
            });
        }

        var node = BuildIq(Global.TypeSet, Global.ServerGroup, Global.XmlnsGroup,
            children.ToArray());

        var result = await _socket.SendQueryAsync(node);
        return ParseCommunityMetadata(result);
    }

    public async Task<CommunityMetadata> GetCommunityMetadataAsync(Jid communityJid)
    {
        var node = BuildIq(Global.TypeGet, communityJid.ToString(), Global.XmlnsGroup,
            new BinaryNode
            {
                Tag = Global.Query,
                Attrs = new Dictionary<string, string> { [Global.Request] = "interactive" }
            });

        var result = await _socket.SendQueryAsync(node);
        return ParseCommunityMetadata(result);
    }

    public async Task<Jid[]> GetCommunityGroupsAsync(Jid communityJid)
    {
        var node = BuildIq(Global.TypeGet, communityJid.ToString(), Global.XmlnsGroup,
            new BinaryNode { Tag = Tags.SubGroups });

        var result = await _socket.SendQueryAsync(node);
        return result.FindChild(Tags.SubGroups)?.FindChildren(Tags.Group)
            .Select(g => Jid.Parse(g.GetAttr(Global.Id) ?? g.GetAttr(Global.Jid) ?? ""))
            .ToArray() ?? [];
    }

    public async Task LinkGroupToCommunityAsync(Jid communityJid, Jid groupJid)
    {
        var node = BuildIq(Global.TypeSet, communityJid.ToString(), Global.XmlnsGroup,
            new BinaryNode
            {
                Tag = Tags.Links,
                Content = new BinaryNodeList(
                [
                    new BinaryNode
                    {
                        Tag = Tags.Link,
                        Attrs = new Dictionary<string, string>
                        {
                            [Global.LinkType] = "sub_group",
                            [Global.Jid] = groupJid.ToString()
                        }
                    }
                ])
            });

        await _socket.SendQueryAsync(node);
    }

    public async Task UnlinkGroupFromCommunityAsync(Jid communityJid, Jid groupJid)
    {
        var node = BuildIq(Global.TypeSet, communityJid.ToString(), Global.XmlnsGroup,
            new BinaryNode
            {
                Tag = Tags.Unlinks,
                Content = new BinaryNodeList(
                [
                    new BinaryNode
                    {
                        Tag = Tags.Unlink,
                        Attrs = new Dictionary<string, string>
                        {
                            [Global.LinkType] = "sub_group",
                            [Global.Jid] = groupJid.ToString()
                        }
                    }
                ])
            });

        await _socket.SendQueryAsync(node);
    }

    public async Task DeactivateCommunityAsync(Jid communityJid)
    {
        var node = BuildIq(Global.TypeSet, communityJid.ToString(), Global.XmlnsGroup,
            new BinaryNode { Tag = Tags.Delete });

        await _socket.SendQueryAsync(node);
    }

    private BinaryNode BuildIq(string type, string to, string xmlns, params BinaryNode[] children)
    {
        return new BinaryNode
        {
            Tag = Tags.Iq,
            Attrs = new Dictionary<string, string>
            {
                [Global.Id] = GenerateId(),
                [Global.To] = to,
                [Global.Type] = type,
                [Global.Xmlns] = xmlns
            },
            Content = new BinaryNodeList(children)
        };
    }

    private static NewsletterMetadata ParseNewsletterMetadata(BinaryNode response)
    {
        var n = response.FindChild("newsletter") ?? response;
        return ParseNewsletterFromNode(n);
    }

    private static NewsletterMetadata ParseNewsletterFromNode(BinaryNode n) =>
        new()
        {
            Id = Jid.Parse(n.GetAttr(Global.Id) ?? n.GetAttr(Global.Jid) ?? ""),
            Name = ExtractChildText(n, Global.Name) ?? n.GetAttr(Global.Name) ?? "",
            Description = ExtractChildText(n, Tags.Description),
            SubscriberCount = ParseInt(n.GetAttr("subscribers")),
            PictureUrl = n.GetAttr("picture"),
            State = n.GetAttr("state") ?? "active"
        };

    private static CommunityMetadata ParseCommunityMetadata(BinaryNode response)
    {
        var g = response.FindChild(Tags.Group) ?? response;
        return new CommunityMetadata
        {
            Id = Jid.Parse(g.GetAttr(Global.Id) ?? g.GetAttr(Global.Jid) ?? ""),
            Name = g.GetAttr(Global.Subject) ?? "",
            Description = ExtractChildText(g, Tags.Description),
            Owner = g.GetAttr("creator") != null ? Jid.Parse(g.GetAttr("creator")!) : null,
            LinkedGroups = g.FindChild(Tags.SubGroups)?.FindChildren(Tags.Group)
                .Select(sg => Jid.Parse(sg.GetAttr(Global.Id) ?? sg.GetAttr(Global.Jid) ?? ""))
                .ToArray() ?? []
        };
    }

    private static string? ExtractChildText(BinaryNode parent, string tag)
    {
        var child = parent.FindChild(tag);
        if (child == null) return null;
        if (child.ContentBytes != null)
            return Encoding.UTF8.GetString(child.ContentBytes);
        return child.Content is BinaryNodeString s ? s.Value : null;
    }

    private static int ParseInt(string? val) =>
        val != null && int.TryParse(val, out var n) ? n : 0;

    private static string GenerateId() =>
        $"{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds():X}"[..12];
}

public class NewsletterMetadata
{
    public Jid Id { get; set; } = null!;
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    public int SubscriberCount { get; set; }
    public string? PictureUrl { get; set; }
    public string State { get; set; } = "active";
}

public class CommunityMetadata
{
    public Jid Id { get; set; } = null!;
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    public Jid? Owner { get; set; }
    public Jid[] LinkedGroups { get; set; } = [];
}
