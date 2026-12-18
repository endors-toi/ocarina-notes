using System.Globalization;

namespace OcarinaNotes;

public static class ItemArt
{
    public const string Unknown = "unknown";
    const string ActorKey = "actor:";
    const string KindKey = "item:";
    const string MagicKey = "magic:";
    const string SongKey = "song:";
    const string RupeePrefix = "Obj_Rupee_";
    const string RupeePart = "Rupee_";
    const string HeartPart = "Heart";
    const string BundlePart = "Bundle";
    const string MagicJarPart = "MagicJar";
    const string MagicJarIcon = "MapIconShopMedicine_00";
    const string NormalPart = "Normal";
    const string ChestPrefix = "TBox_";
    const string FairyPrefix = "Obj_Fairy";
    const string FairyIcon = "Item_Bottle_Fairy";
    const string HeartPiece = "Obj_Heart_Piece";
    const string AmiiboPouch = "Pouch_Amiibo";

    static readonly string[] ItemKinds =
    {
        "Item_DekuNut", "Item_DekuStick", "Item_DekuNut", "Item_Bomb", "Item_Bombchu", "Weapon_Range_SlingShot", "Weapon_Range_Bow", "Item_Boomerang",
        "Item_Hookshot", "Item_Hammer", "Item_Bottle_RedPotion", "Item_Bottle_BluePotion", "Item_Bottle_GreenPotion", "Item_Bottle_Fairy",
        "Item_Bottle_Milk", "Item_Bottle_Poe", "Item_Bottle_BigPoe"
    };

    static readonly string[] MagicKinds = { "Item_DinFire", "Item_FaroreWind", "Item_NayruLove", "Item_Arrow_Fire", "Item_Arrow_Ice", "Item_Arrow_Light", "Armor_GlassTruth" };

    static readonly string[] Forms = { "Item", "Weapon", "Armor", "Armor_Child", "Armor_Adult", "Obj" };

    public static string Actor(string? id) => id is null ? Unknown : ActorKey + id;

    public static string ItemKind(long index) => KindKey + index.ToString(CultureInfo.InvariantCulture);

    public static string Magic(long index) => MagicKey + index.ToString(CultureInfo.InvariantCulture);

    public static string? Song(string id, MessageNames names)
    {
        var index = names.Find(id) is { } name ? Quests.IndexOf(names.SongTitles, name) : -1;
        return index < 0 ? null : SongKey + index.ToString(CultureInfo.InvariantCulture);
    }

    public static Bitmap? Resolve(string? key, StudioAssets? art, KitAssets? kit)
    {
        if (key is null)
            return null;
        if (key == Unknown)
            return Kit.Trimmed(kit, KitArt.QuizIcon, Kit.Text);
        if (key == ActorKey + AmiiboPouch)
            return Kit.Trimmed(kit, KitArt.AmiiboIcon, Kit.Text);
        if (art is null)
            return null;
        if (key.StartsWith(ActorKey, StringComparison.Ordinal))
            return ActorIcon(key[ActorKey.Length..], art);
        if (key.StartsWith(KindKey, StringComparison.Ordinal))
            return Table(ItemKinds, key[KindKey.Length..], art);
        if (key.StartsWith(MagicKey, StringComparison.Ordinal))
            return Table(MagicKinds, key[MagicKey.Length..], art);
        if (key.StartsWith(SongKey, StringComparison.Ordinal) && int.TryParse(key[SongKey.Length..], NumberStyles.None, CultureInfo.InvariantCulture, out var song))
            return art.Stamp(StudioArt.SongFamily, $"OcarinaMelodyIcon_{song:00}")?.Bitmap;
        return null;
    }

    static Bitmap? Table(string[] table, string text, StudioAssets art) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var index) && index < table.Length
            ? art.Stamp(StudioArt.ItemFamily, table[index])?.Bitmap
            : null;

    static Bitmap? ActorIcon(string id, StudioAssets art)
    {
        if (HistoryWords.IsRaw(id))
            return null;
        if (id.StartsWith(HistoryWords.ShopPrefix, StringComparison.Ordinal))
            id = id[HistoryWords.ShopPrefix.Length..];
        if (id.StartsWith(ChestPrefix, StringComparison.Ordinal))
            id = id[ChestPrefix.Length..];
        if (id.StartsWith(RupeePart, StringComparison.Ordinal))
            id = RupeePrefix + id[RupeePart.Length..];
        if (id == HeartPiece)
            return art.Stamp(StudioArt.MapIconFamily, KitArt.HeartPieceMarker)?.Bitmap;
        if (id.StartsWith(FairyPrefix, StringComparison.Ordinal))
            return art.Stamp(StudioArt.ItemFamily, FairyIcon)?.Bitmap;
        if (id.StartsWith(RupeePrefix, StringComparison.Ordinal))
            return art.Stamp(StudioArt.RupeeFamily, id)?.Bitmap;
        if (art.Stamp(StudioArt.ItemFamily, id)?.Bitmap is { } exact)
            return exact;
        var tail = id.IndexOf('_') is var cut and > 0 ? id[(cut + 1)..] : id;
        foreach (var form in Forms)
            if ((art.Stamp(StudioArt.ItemFamily, $"{form}_{id}") ?? art.Stamp(StudioArt.ItemFamily, $"{form}_{tail}"))?.Bitmap is { } found)
                return found;
        foreach (var name in new[] { id, tail })
        {
            if (name.Split('_')[0] == HeartPart)
                return art.Stamp(StudioArt.HeartFamily, StudioArt.Heart)?.Bitmap;
            if (name.Split('_')[0] == MagicJarPart)
                return art.Stamp(StudioArt.MapIconFamily, MagicJarIcon)?.Bitmap;
            if (name.IndexOf(BundlePart, StringComparison.Ordinal) is not (var bundle and > 0))
                continue;
            var item = name[..bundle];
            foreach (var form in Forms)
                if ((art.Stamp(StudioArt.ItemFamily, $"{form}_{item}") ?? art.Stamp(StudioArt.ItemFamily, $"{form}_{item}_{NormalPart}"))?.Bitmap is { } bundled)
                    return bundled;
        }
        return null;
    }
}
