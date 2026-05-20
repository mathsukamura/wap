using System.Text;
using Wap.Core;
using Wap.Types;

namespace Wap.Socket;

public static class BusinessExtensions
{
    public static async Task<BusinessProfile?> GetBusinessProfileAsync(this WapSocket socket, Jid jid)
    {
        var node = new BinaryNode
        {
            Tag = Tags.Iq,
            Attrs = new Dictionary<string, string>
            {
                [Global.Id] = GenerateId(),
                [Global.To] = "s.whatsapp.net",
                [Global.Type] = Global.TypeGet,
                [Global.Xmlns] = Global.XmlnsBiz
            },
            Content = new BinaryNodeList(
            [
                new BinaryNode
                {
                    Tag = Tags.BusinessProfile,
                    Attrs = new Dictionary<string, string> { [Global.V] = "244" },
                    Content = new BinaryNodeList(
                    [
                        new BinaryNode
                        {
                            Tag = Tags.Profile,
                            Attrs = new Dictionary<string, string> { [Global.Jid] = jid.ToString() }
                        }
                    ])
                }
            ])
        };

        var result = await socket.SendQueryAsync(node);
        return ParseBusinessProfile(result);
    }

    public static async Task UpdateBusinessProfileAsync(
        this WapSocket socket, BusinessProfileUpdate update)
    {
        var profileChildren = new List<BinaryNode>();

        if (update.Description != null)
            profileChildren.Add(StringNode("description", update.Description));
        if (update.Address != null)
            profileChildren.Add(StringNode("address", update.Address));
        if (update.Email != null)
            profileChildren.Add(StringNode("email", update.Email));
        if (update.Website != null)
            profileChildren.Add(StringNode("website", update.Website));
        if (update.Category != null)
            profileChildren.Add(StringNode("category", update.Category));

        var node = new BinaryNode
        {
            Tag = Tags.Iq,
            Attrs = new Dictionary<string, string>
            {
                [Global.Id] = GenerateId(),
                [Global.To] = "s.whatsapp.net",
                [Global.Type] = Global.TypeSet,
                [Global.Xmlns] = Global.XmlnsBiz
            },
            Content = new BinaryNodeList(
            [
                new BinaryNode
                {
                    Tag = Tags.BusinessProfile,
                    Attrs = new Dictionary<string, string> { [Global.V] = "244" },
                    Content = new BinaryNodeList(profileChildren.ToArray())
                }
            ])
        };

        await socket.SendQueryAsync(node);
    }

    public static async Task<CatalogResult> GetCatalogAsync(
        this WapSocket socket, Jid jid, int limit = 10, string? cursor = null)
    {
        var attrs = new Dictionary<string, string>
        {
            [Global.Jid] = jid.ToString(),
            [Global.AllowShopSource] = "true"
        };

        var queryAttrs = new Dictionary<string, string>
        {
            [Global.Limit] = limit.ToString()
        };
        if (cursor != null)
            queryAttrs[Global.After] = cursor;

        var node = new BinaryNode
        {
            Tag = Tags.Iq,
            Attrs = new Dictionary<string, string>
            {
                [Global.Id] = GenerateId(),
                [Global.To] = "s.whatsapp.net",
                [Global.Type] = Global.TypeGet,
                [Global.Xmlns] = Global.XmlnsBizCatalog
            },
            Content = new BinaryNodeList(
            [
                new BinaryNode
                {
                    Tag = Tags.ProductCatalog,
                    Attrs = attrs,
                    Content = new BinaryNodeList(
                    [
                        new BinaryNode { Tag = Tags.Paging, Attrs = queryAttrs }
                    ])
                }
            ])
        };

        var result = await socket.SendQueryAsync(node);
        return ParseCatalog(result);
    }

    public static async Task<ProductInfo?> GetProductAsync(
        this WapSocket socket, Jid jid, string productId)
    {
        var node = new BinaryNode
        {
            Tag = Tags.Iq,
            Attrs = new Dictionary<string, string>
            {
                [Global.Id] = GenerateId(),
                [Global.To] = "s.whatsapp.net",
                [Global.Type] = Global.TypeGet,
                [Global.Xmlns] = Global.XmlnsBizCatalog
            },
            Content = new BinaryNodeList(
            [
                new BinaryNode
                {
                    Tag = Tags.ProductCatalog,
                    Attrs = new Dictionary<string, string> { [Global.Jid] = jid.ToString() },
                    Content = new BinaryNodeList(
                    [
                        new BinaryNode
                        {
                            Tag = Tags.Product,
                            Attrs = new Dictionary<string, string> { [Global.Id] = productId }
                        }
                    ])
                }
            ])
        };

        var result = await socket.SendQueryAsync(node);
        var productNode = result.FindChild(Tags.ProductCatalog)?.FindChild(Tags.Product);
        return productNode != null ? ParseProduct(productNode) : null;
    }

    public static async Task<CollectionInfo[]> GetCollectionsAsync(
        this WapSocket socket, Jid jid, int limit = 50)
    {
        var node = new BinaryNode
        {
            Tag = Tags.Iq,
            Attrs = new Dictionary<string, string>
            {
                [Global.Id] = GenerateId(),
                [Global.To] = "s.whatsapp.net",
                [Global.Type] = Global.TypeGet,
                [Global.Xmlns] = Global.XmlnsBizCatalog
            },
            Content = new BinaryNodeList(
            [
                new BinaryNode
                {
                    Tag = Tags.Collections,
                    Attrs = new Dictionary<string, string>
                    {
                        [Global.BizJid] = jid.ToString(),
                        [Global.Limit] = limit.ToString()
                    }
                }
            ])
        };

        var result = await socket.SendQueryAsync(node);
        return result.FindChild(Tags.Collections)?.FindChildren(Tags.Collection)
            .Select(ParseCollection).ToArray() ?? [];
    }

    private static BusinessProfile? ParseBusinessProfile(BinaryNode response)
    {
        var profileNode = response.FindChild(Tags.BusinessProfile)?.FindChild(Tags.Profile);
        if (profileNode == null) return null;

        return new BusinessProfile
        {
            Jid = Jid.Parse(profileNode.GetAttr(Global.Jid) ?? ""),
            Description = ExtractChildText(profileNode, "description"),
            Address = ExtractChildText(profileNode, "address"),
            Email = ExtractChildText(profileNode, "email"),
            Website = ExtractChildText(profileNode, "website"),
            Category = ExtractChildText(profileNode, "category"),
            BusinessHours = ParseBusinessHours(profileNode.FindChild("business_hours"))
        };
    }

    private static CatalogResult ParseCatalog(BinaryNode response)
    {
        var catalogNode = response.FindChild(Tags.ProductCatalog);
        var products = catalogNode?.FindChildren(Tags.Product)
            .Select(ParseProduct).ToArray() ?? [];

        var pagingNode = catalogNode?.FindChild(Tags.Paging);
        var nextCursor = pagingNode?.GetAttr(Global.After);

        return new CatalogResult
        {
            Products = products,
            NextCursor = nextCursor
        };
    }

    private static ProductInfo ParseProduct(BinaryNode node) =>
        new()
        {
            Id = node.GetAttr(Global.Id) ?? "",
            Name = ExtractChildText(node, Global.Name) ?? "",
            Description = ExtractChildText(node, "description"),
            Price = ExtractChildText(node, "price"),
            Currency = ExtractChildText(node, "currency"),
            ImageUrl = ExtractChildText(node, "image_url"),
            Url = ExtractChildText(node, "url"),
            IsHidden = node.GetAttr("is_hidden") == "true"
        };

    private static CollectionInfo ParseCollection(BinaryNode node) =>
        new()
        {
            Id = node.GetAttr(Global.Id) ?? "",
            Name = ExtractChildText(node, Global.Name) ?? "",
            ProductIds = node.FindChildren(Tags.Product)
                .Select(p => p.GetAttr(Global.Id) ?? "")
                .Where(id => id.Length > 0).ToArray()
        };

    private static Dictionary<string, BusinessDayHours>? ParseBusinessHours(BinaryNode? node)
    {
        if (node == null) return null;

        var hours = new Dictionary<string, BusinessDayHours>();
        foreach (var dayNode in node.FindChildren("day"))
        {
            var day = dayNode.GetAttr("day_of_week") ?? "";
            hours[day] = new BusinessDayHours
            {
                OpenTime = dayNode.GetAttr("open_time") ?? "",
                CloseTime = dayNode.GetAttr("close_time") ?? "",
                Mode = dayNode.GetAttr("mode") ?? "open_with_hours"
            };
        }
        return hours;
    }

    private static string? ExtractChildText(BinaryNode parent, string tag)
    {
        var child = parent.FindChild(tag);
        if (child == null) return null;
        return child.ContentBytes != null
            ? Encoding.UTF8.GetString(child.ContentBytes)
            : null;
    }

    private static BinaryNode StringNode(string tag, string value) =>
        new()
        {
            Tag = tag,
            Content = new BinaryNodeString(value)
        };

    private static string GenerateId() =>
        $"{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds():X}"[..12];
}

public class BusinessProfile
{
    public Jid Jid { get; set; } = null!;
    public string? Description { get; set; }
    public string? Address { get; set; }
    public string? Email { get; set; }
    public string? Website { get; set; }
    public string? Category { get; set; }
    public Dictionary<string, BusinessDayHours>? BusinessHours { get; set; }
}

public class BusinessProfileUpdate
{
    public string? Description { get; set; }
    public string? Address { get; set; }
    public string? Email { get; set; }
    public string? Website { get; set; }
    public string? Category { get; set; }
}

public class BusinessDayHours
{
    public string OpenTime { get; set; } = "";
    public string CloseTime { get; set; } = "";
    public string Mode { get; set; } = "open_with_hours";
}

public class CatalogResult
{
    public ProductInfo[] Products { get; set; } = [];
    public string? NextCursor { get; set; }
}

public class ProductInfo
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    public string? Price { get; set; }
    public string? Currency { get; set; }
    public string? ImageUrl { get; set; }
    public string? Url { get; set; }
    public bool IsHidden { get; set; }
}

public class CollectionInfo
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string[] ProductIds { get; set; } = [];
}
