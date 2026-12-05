using System.Text;

namespace AnomalyDonationBridge.Persistence;

public sealed record TemplateTag(string Id, string Name, string ColorId);
public sealed record TemplateTagColor(string Id, string Name, string Hex);

public static class TemplateTagPalette
{
    public static IReadOnlyList<TemplateTagColor> Colors { get; } =
    [
        new("wine", "Приглушённый бордо", "#CF9DA2"), new("rose", "Пыльная роза", "#D6ABB8"),
        new("clay", "Терракота", "#D8AA91"), new("sand", "Песок", "#D6BD8B"),
        new("olive", "Оливковый", "#C4C58E"), new("pine", "Шалфей", "#A5C7B1"),
        new("teal", "Морская волна", "#9FC5C3"), new("slate", "Серо-синий", "#A9BFD6"),
        new("iris", "Ирис", "#B0ADD9"), new("lilac", "Лаванда", "#C2ADD8"),
        new("mauve", "Дымчатый лиловый", "#CFA8C9"), new("smoke", "Серебристый", "#B9BEC5")
    ];

    public static TemplateTagColor Find(string? id) =>
        Colors.FirstOrDefault(color => color.Id == id) ?? Colors[^1];

    public static string Pick(IEnumerable<TemplateTag> tags)
    {
        var used = tags.Select(tag => tag.ColorId).ToHashSet(StringComparer.Ordinal);
        var free = Colors.Where(color => !used.Contains(color.Id)).ToList();
        return free.Count == 0 ? Colors[Random.Shared.Next(Colors.Count)].Id : free[Random.Shared.Next(free.Count)].Id;
    }
}

public enum TemplatePriceOrder { AsListed, Ascending, Descending, TagPriority }

// Tag metadata intentionally does not become part of a game command, donor rule,
// or portable action. The scope distinguishes cards in different profiles.
public sealed record TemplateTagCatalog
{
    public const int MaxNameLength = 48;
    public List<TemplateTag> Tags { get; init; } = [];
    public Dictionary<string, List<string>> Cards { get; init; } = new(StringComparer.Ordinal);

    public static string CardKey(string profileId, bool userPreset, string cardId) =>
        $"{profileId.Length}:{profileId}/{(userPreset ? "user" : "active")}/{cardId}";

    public IReadOnlyList<string> ForCard(string key) =>
        Cards.TryGetValue(key, out var tags) ? tags : [];

    public static string NormalizeName(string? name)
    {
        var normalized = string.Join(' ', (name ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (normalized.Length is 0 or > MaxNameLength || normalized.Any(char.IsControl))
            throw new ArgumentException($"Название тега должно содержать от 1 до {MaxNameLength} символов.");
        return normalized.Normalize(NormalizationForm.FormC);
    }

    public TemplateTagCatalog SetMembership(string card, string id, bool included)
    {
        if (included && !Tags.Any(tag => tag.Id == id)) return this;
        var existing = ForCard(card);
        if (existing.Contains(id, StringComparer.Ordinal) == included) return this;
        List<string> ids = included ? [.. existing, id] : existing.Where(value => value != id).ToList();
        return UpdateCard(card, ids);
    }

    public TemplateTagCatalog CreateForCard(string card, string name, string colorId)
    {
        name = NormalizeName(name);
        var existing = Tags.FirstOrDefault(tag => string.Equals(tag.Name, name, StringComparison.OrdinalIgnoreCase));
        if (existing is not null) return SetMembership(card, existing.Id, true);
        var catalog = AppendTag(name, colorId);
        return catalog.SetMembership(card, catalog.Tags[^1].Id, true);
    }

    public TemplateTagCatalog CreateTag(string name, string colorId)
    {
        name = NormalizeName(name);
        if (Tags.Any(tag => string.Equals(tag.Name, name, StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException("Тег с таким названием уже существует.");
        return AppendTag(name, colorId);
    }

    private TemplateTagCatalog AppendTag(string name, string colorId)
    {
        var created = new TemplateTag(Guid.NewGuid().ToString("N"), name, TemplateTagPalette.Find(colorId).Id);
        return this with { Tags = [.. Tags, created] };
    }

    public TemplateTagCatalog Edit(string id, string name, string colorId)
    {
        name = NormalizeName(name);
        if (Tags.Any(tag => tag.Id != id && string.Equals(tag.Name, name, StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException("Тег с таким названием уже существует.");
        return this with
        {
            Tags = Tags.Select(tag => tag.Id == id ? tag with
            {
                Name = name, ColorId = TemplateTagPalette.Find(colorId).Id
            } : tag).ToList()
        };
    }

    public TemplateTagCatalog MoveTag(string sourceId, string targetId, bool after)
    {
        if (sourceId == targetId) return this;
        var source = Tags.FindIndex(tag => tag.Id == sourceId);
        var target = Tags.FindIndex(tag => tag.Id == targetId);
        if (source < 0 || target < 0) return this;
        var index = target + (after ? 1 : 0) - (source < target ? 1 : 0);
        if (source == index) return this;
        var tags = new List<TemplateTag>(Tags);
        tags.RemoveAt(source);
        tags.Insert(index, Tags[source]);
        return this with { Tags = tags };
    }

    public TemplateTagCatalog Delete(string id) => this with
    {
        Tags = Tags.Where(tag => tag.Id != id).ToList(),
        Cards = Cards.Select(pair => (pair.Key, Ids: pair.Value.Where(value => value != id).ToList()))
            .Where(pair => pair.Ids.Count > 0).ToDictionary(pair => pair.Key, pair => pair.Ids, StringComparer.Ordinal)
    };

    public TemplateTagCatalog CopyCard(string source, string destination) => UpdateCard(destination, ForCard(source).ToList());
    public TemplateTagCatalog RemoveCard(string key) => UpdateCard(key, []);

    public TemplateTagCatalog CopyForProfile(IEnumerable<(string Source, string Destination)> copies)
    {
        var definitions = Tags.ToDictionary(tag => tag.Id, tag => tag with { Id = Guid.NewGuid().ToString("N") }, StringComparer.Ordinal);
        var cards = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var (source, destination) in copies)
        {
            var ids = ForCard(source).Where(definitions.ContainsKey).Select(id => definitions[id].Id).ToList();
            if (ids.Count > 0) cards[destination] = ids;
        }
        return new() { Tags = Tags.Select(tag => definitions[tag.Id]).ToList(), Cards = cards };
    }

    private TemplateTagCatalog UpdateCard(string key, List<string> ids)
    {
        var cards = new Dictionary<string, List<string>>(Cards, StringComparer.Ordinal);
        if (ids.Count == 0) cards.Remove(key);
        else cards[key] = ids;
        return this with { Cards = cards };
    }

    internal static TemplateTagCatalog Normalize(TemplateTagCatalog? source)
    {
        if (source is null) return new();
        var tags = new List<TemplateTag>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var tag in source.Tags ?? [])
        {
            if (tag is null || string.IsNullOrWhiteSpace(tag.Id) || ids.Contains(tag.Id)) continue;
            string name;
            try { name = NormalizeName(tag.Name); }
            catch (ArgumentException) { continue; }
            if (!names.Add(name)) continue;
            ids.Add(tag.Id);
            tags.Add(tag with { Name = name, ColorId = TemplateTagPalette.Find(tag.ColorId).Id });
        }
        var cards = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var (card, assigned) in source.Cards ?? [])
        {
            var valid = (assigned ?? []).Where(ids.Contains).Distinct(StringComparer.Ordinal).ToList();
            if (valid.Count > 0) cards[card] = valid;
        }
        return new() { Tags = tags, Cards = cards };
    }
}
