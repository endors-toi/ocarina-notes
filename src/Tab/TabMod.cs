using System.Buffers.Binary;
using ZstdSharp;

namespace OcarinaNotes;

public sealed record TabModFile(string Relative, byte[] Bytes);

public static class TabMod
{
    public const string Folder = "mods\\OcarinaNotes";
    public const string OffFolder = "mods\\_OcarinaNotes";
    public const string ProbeFolder = "mods\\OcarinaNotesProbe";
    public const string ModsFolder = "mods";
    public const string ScreenName = "OcarinaNotes_00";
    const string ThreadsScreen = "ChallengeMenu_00";
    const string ModuleName = "OcarinaNotes.module";
    const string MinusPath = "Sequence/MinusMenu.module.ainb";
    const string MapPath = "Sequence/Map.module.ainb";
    const string ThreadsPath = "Sequence/ChallengeLog.module.ainb";
    const string TabPath = "Sequence/OcarinaNotes.module.ainb";
    const string ScreensPath = "RSDB/UIScreen.Product.111.rstbl.byml.zs";
    const string LoadPath = "Sequence/LoadResidentScreen.110.module.ainb";
    const string DestroyPath = "Sequence/DestroySceneCommon.110.module.ainb";
    const string AddressPath = "System/AddressTable/Product.111.Nin_Ounce_NVN2.atbl.byml.zs";
    const string ArchiveFormat = "UI/Layout2Archive/{0}.Product.100.Nin_Ounce_NVN2.blarc";
    const string AddressFormat = "UI/Layout2Archive/{0}.Product.Nin_Ounce_NVN2.blarc";
    const int Copies = 4;
    const string OpenedFlag = "UI_IsOpenChallengeMenuOnce";
    const int Category = 7;
    static readonly HashSet<string> AllowedScreens = new(StringComparer.Ordinal) { ScreenName, "ActionGuide_00", "MenuBG_00", "MenuOverlay_00" };
    static readonly string[] EnvSets = { "Tapestry", "ImportantMenu" };

    public static string RomfsRelative(string path) => "romfs\\" + path.Replace('/', '\\');

    public static IReadOnlyList<TabModFile> Build(string install, Logger log, string envSet = "", Action<string>? layoutDocument = null)
    {
        if (envSet.Length > 0 && !EnvSets.Contains(envSet))
            throw new InvalidDataException($"the tab's env set '{envSet}' is not one the game's − menu applies ({string.Join(", ", EnvSets)})");
        var romfs = Path.Combine(install, "romfs");
        var minus = Graph(romfs, MinusPath);
        var map = Graph(romfs, MapPath);
        var threads = Graph(romfs, ThreadsPath);
        var load = Graph(romfs, LoadPath);
        var destroy = Graph(romfs, DestroyPath);
        var screensFrame = File.ReadAllBytes(Path.Combine(romfs, ScreensPath.Replace('/', '\\')));
        var screensPlain = Zs.Plain(screensFrame);
        var screens = Byml.Read(screensPlain);
        var version = BinaryPrimitives.ReadUInt16LittleEndian(screensPlain.AsSpan(2));
        Prove(ScreensPath, screensPlain, BymlWriter.Write(screens, version));
        var addressPlain = Zs.Unwrap(install, File.ReadAllBytes(Path.Combine(romfs, AddressPath.Replace('/', '\\'))))
            ?? throw new InvalidDataException($"{AddressPath} does not unpack");
        var addresses = Byml.Read(addressPlain);
        var (addressVersion, addressBig) = BymlWriter.Header(addressPlain);
        Prove(AddressPath, addressPlain, BymlWriter.Write(addresses, addressVersion, addressBig));
        var archive = Archive(install, log, layoutDocument);
        EditLoad(load.Graph);
        EditDestroy(destroy.Graph);
        var addressBytes = BymlWriter.Write(AddAddress(addresses), addressVersion, addressBig);
        var loadBytes = Ainb.Write(load.Graph);
        var destroyBytes = Ainb.Write(destroy.Graph);
        CheckLoad(Ainb.Read(loadBytes));
        CheckDestroy(Ainb.Read(destroyBytes));
        CheckAddresses(Byml.Read(addressBytes), Byml.Map(addresses)!.Count + 1);

        var closeTemplate = minus.Graph.Nodes[23];
        Expect(closeTemplate, "SeqOneShotCloseScreen", MinusPath, 23);
        EditTab(threads.Graph, closeTemplate, envSet);
        if (envSet.Length > 0)
            log.Write($"Tab: the tab's graph applies the env set '{envSet}' (TestTabEnvSet)");
        EditMinus(minus.Graph);
        EditMap(map.Graph);
        var rows = AddScreen(screens);

        var tabBytes = Ainb.Write(threads.Graph);
        var minusBytes = Ainb.Write(minus.Graph);
        var mapBytes = Ainb.Write(map.Graph);
        var screensBytes = BymlWriter.Write(rows, version);
        CheckTab(Ainb.Read(tabBytes), envSet);
        CheckMinus(Ainb.Read(minusBytes));
        CheckMap(Ainb.Read(mapBytes));
        CheckScreens(Byml.Read(screensBytes), Byml.List(screens)!.Count + 1);
        return new[]
        {
            new TabModFile(RomfsRelative(MinusPath), minusBytes),
            new TabModFile(RomfsRelative(MapPath), mapBytes),
            new TabModFile(RomfsRelative(TabPath), tabBytes),
            new TabModFile(RomfsRelative(LoadPath), loadBytes),
            new TabModFile(RomfsRelative(DestroyPath), destroyBytes),
            new TabModFile(RomfsRelative(ScreensPath), Packed(ScreensPath, screensBytes)),
            new TabModFile(RomfsRelative(AddressPath), Packed(AddressPath, addressBytes)),
            new TabModFile(RomfsRelative(string.Format(ArchiveFormat, TabLayout.Category) + ".zs"), Packed("the tab's archive", archive))
        };
    }

    static byte[] Packed(string what, byte[] data)
    {
        var packed = Pack(data);
        if (!Zs.Plain(packed).AsSpan().SequenceEqual(data))
            throw new InvalidDataException($"{what} does not unpack to what was packed");
        return packed;
    }

    static byte[] Archive(string install, Logger log, Action<string>? layoutDocument)
    {
        var path = string.Format(ArchiveFormat, "Common") + ".zs";
        var plain = Zs.Unwrap(install, File.ReadAllBytes(Path.Combine(install, "romfs", path.Replace('/', '\\'))))
            ?? throw new InvalidDataException($"{path} does not unpack");
        var files = Sarc.Read(plain);
        Prove(path, plain, Sarc.Write(files));
        var layouts = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (var file in files)
            if (file.Name.EndsWith(".buil", StringComparison.Ordinal))
                layouts.TryAdd(file.Name[..^5], file.Data);
        BuilLayout Source(string reference)
        {
            var parts = reference.Split('/');
            if (parts.Length != 2 || parts[0] != "Common")
                throw new InvalidDataException($"{reference}: the tab's layout reads only the Common archive");
            return new BuilLayout(layouts.TryGetValue(parts[1], out var data) ? data : throw new InvalidDataException($"{parts[1]} is not in the Common archive"));
        }
        foreach (var source in TabLayout.Sources)
        {
            var original = layouts[source.Split('/')[1]];
            var again = BuilLayout.Build(new BuilDocument { Base = source }, Source);
            Prove(source, original, again);
        }
        var baseLayout = Source(TabLayout.Base);
        var document = TabLayout.Document(baseLayout.Panes().Count);
        var layout = BuilLayout.Build(document, Source);
        layoutDocument?.Invoke(BuilLayout.Json(document, Source(TabLayout.Base), install));
        var found = new SortedDictionary<string, byte[]>(StringComparer.Ordinal);
        var todo = new Stack<string>(NamedLayouts(layout, layouts.Keys));
        while (todo.Count > 0)
        {
            var name = todo.Pop();
            if (found.ContainsKey(name))
                continue;
            var part = layouts.GetValueOrDefault(name) ?? throw new InvalidDataException($"part {name} is not in the Common archive");
            found[name] = part;
            foreach (var next in NamedLayouts(part, layouts.Keys))
                todo.Push(next);
        }
        found.Remove(TabLayout.Name);
        found.Remove(TabLayout.Base.Split('/')[1]);
        var entries = new List<SarcFile>();
        foreach (var (name, data) in found.Prepend(new(TabLayout.Name, layout)))
            for (var i = 0; i < Copies; i++)
                entries.Add(new SarcFile(name + ".buil", data));
        var archive = Sarc.Write(entries);
        var read = Sarc.Read(archive);
        if (read.Count != entries.Count || read.Where(f => f.Name == TabLayout.Name + ".buil").Any(f => !f.Data.AsSpan().SequenceEqual(layout)))
            throw new InvalidDataException("the tab's archive does not read back");
        log.Write($"Pause tab: the archive holds {TabLayout.Name} ({layout.Length} bytes) and {found.Count} part layouts ({string.Join(", ", found.Keys)}), {Copies} copies each");
        return archive;
    }

    static IEnumerable<string> NamedLayouts(byte[] data, IEnumerable<string> known)
    {
        var names = new HashSet<string>(new BuilLayout(data).PartLayouts(), StringComparer.Ordinal);
        var words = System.Text.RegularExpressions.Regex.Matches(System.Text.Encoding.Latin1.GetString(data), "[A-Za-z0-9_]{3,}").Select(m => m.Value).ToHashSet(StringComparer.Ordinal);
        names.UnionWith(known.Where(words.Contains));
        return names.Order(StringComparer.Ordinal);
    }

    static void InsertChildAfter(AinbGraph g, int after, int node, string path)
    {
        var parent = g.Nodes.FirstOrDefault(n => n.Links.Any(l => l.Kind == Ainb.LinkChild && l.To == after))
            ?? throw new InvalidDataException($"{path}: no node has [{after}] as a child");
        var at = parent.Links.FindIndex(l => l.Kind == Ainb.LinkChild && l.To == after);
        parent.Links.Insert(at + 1, new AinbLink { Kind = Ainb.LinkChild, To = node, Label = "", Rest = new() });
    }

    static int ArchiveNode(AinbGraph g, string name, string category, string path)
    {
        var index = g.Nodes.FindIndex(n => n.Name == name && StringOf(n, "ArchiveCategory") == category);
        if (index < 0)
            throw new InvalidDataException($"{path} has no {name} for {category}");
        if (g.Nodes.Any(n => n.Name == name && StringOf(n, "ArchiveCategory") == TabLayout.Category))
            throw new InvalidDataException($"{path} already names {TabLayout.Category}");
        return index;
    }

    static void EditLoad(AinbGraph g)
    {
        var zeldaNotes = ArchiveNode(g, "SeqExecuteLoadLayoutArchive", "ZeldaNotes", LoadPath);
        var node = g.Nodes[zeldaNotes].Copy();
        SetString(node, "ArchiveCategory", TabLayout.Category);
        InsertChildAfter(g, zeldaNotes, g.Add(node), LoadPath);
    }

    static void EditDestroy(AinbGraph g)
    {
        var zeldaNotes = ArchiveNode(g, "SeqOneShotUnloadLayoutArchive", "ZeldaNotes", DestroyPath);
        var node = g.Nodes[zeldaNotes].Copy();
        SetString(node, "ArchiveCategory", TabLayout.Category);
        InsertChildAfter(g, zeldaNotes, g.Add(node), DestroyPath);
    }

    static void CheckArchiveNode(AinbGraph g, string name, string path)
    {
        var nodes = g.Nodes.Select((n, i) => (n, i)).Where(x => x.n.Name == name && StringOf(x.n, "ArchiveCategory") == TabLayout.Category).ToList();
        if (nodes.Count != 1)
            throw new InvalidDataException($"{path} names {TabLayout.Category} in {nodes.Count} {name} nodes, not 1");
        var parent = g.Nodes.FirstOrDefault(n => n.Links.Any(l => l.Kind == Ainb.LinkChild && l.To == nodes[0].i));
        var zeldaNotes = g.Nodes.FindIndex(n => n.Name == name && StringOf(n, "ArchiveCategory") == "ZeldaNotes");
        if (parent is null || !parent.Links.Any(l => l.Kind == Ainb.LinkChild && l.To == zeldaNotes))
            throw new InvalidDataException($"{path}: the {TabLayout.Category} node is not ZeldaNotes' sibling");
        if (g.Replacement.Length >= 8 && BinaryPrimitives.ReadUInt16LittleEndian(g.Replacement.AsSpan(2)) is var entries and > 0
            && BinaryPrimitives.ReadInt16LittleEndian(g.Replacement.AsSpan(4)) != g.Nodes.Count - entries)
            throw new InvalidDataException($"{path}: the replacement table does not count the added node");
    }

    static void CheckLoad(AinbGraph g) => CheckArchiveNode(g, "SeqExecuteLoadLayoutArchive", LoadPath);

    static void CheckDestroy(AinbGraph g) => CheckArchiveNode(g, "SeqOneShotUnloadLayoutArchive", DestroyPath);

    static string AddressKey => string.Format(AddressFormat, TabLayout.Category);

    static Dictionary<string, object?> AddAddress(object? addresses)
    {
        var map = Byml.Map(addresses) ?? throw new InvalidDataException("the address table is not a map");
        var common = string.Format(AddressFormat, "Common");
        if (map.GetValueOrDefault(common) as string != string.Format(ArchiveFormat, "Common"))
            throw new InvalidDataException($"the address table does not map {common} as expected");
        if (map.ContainsKey(AddressKey))
            throw new InvalidDataException($"the address table already maps {AddressKey}");
        return new Dictionary<string, object?>(map, StringComparer.Ordinal) { [AddressKey] = string.Format(ArchiveFormat, TabLayout.Category) };
    }

    static void CheckAddresses(object? addresses, int expected)
    {
        var map = Byml.Map(addresses) ?? throw new InvalidDataException("the written address table is not a map");
        if (map.Count != expected || map.GetValueOrDefault(AddressKey) as string != string.Format(ArchiveFormat, TabLayout.Category))
            throw new InvalidDataException("the written address table does not map the tab's archive");
    }

    sealed record Loaded(AinbGraph Graph, byte[] Bytes);

    static Loaded Graph(string romfs, string path)
    {
        var bytes = File.ReadAllBytes(Path.Combine(romfs, path.Replace('/', '\\')));
        var graph = Ainb.Read(bytes);
        Prove(path, bytes, Ainb.Write(graph));
        return new Loaded(Ainb.Read(bytes), bytes);
    }

    static void Prove(string path, byte[] original, byte[] again)
    {
        var at = Ainb.FirstDifference(original, again);
        if (at >= 0)
            throw new InvalidDataException($"{path} does not round-trip: the bytes differ first at {at:x} (sizes {original.Length:x} and {again.Length:x})");
    }

    static byte[] Pack(byte[] data)
    {
        using var compressor = new Compressor(19);
        var frame = compressor.Wrap(data).ToArray();
        if (frame.Length < 6 || BinaryPrimitives.ReadUInt32LittleEndian(frame) != 0xFD2FB528)
            throw new InvalidDataException("the screen table did not pack into a zstd frame");
        var descriptor = frame[4];
        var sizeFlag = descriptor >> 6;
        var single = (descriptor & 0x20) != 0;
        var dictionary = descriptor & 3;
        if ((sizeFlag == 0 && !single) || dictionary != 0)
            throw new InvalidDataException("the packed screen table carries no content size or names a dictionary");
        return frame;
    }

    static void Expect(AinbNode node, string name, string path, int index)
    {
        if (node.Name != name)
            throw new InvalidDataException($"{path} node [{index}] is '{node.Name}', not '{name}'");
    }

    static AinbInput Input(AinbNode node, AinbKind kind, string name) =>
        node.Inputs.GetValueOrDefault(kind)?.FirstOrDefault(r => r.Name == name)
        ?? throw new InvalidDataException($"node '{node.Name}' has no {kind} input {name}");

    static AinbImmediate Immediate(AinbNode node, AinbKind kind, string name) =>
        node.Immediates.GetValueOrDefault(kind)?.FirstOrDefault(r => r.Name == name)
        ?? throw new InvalidDataException($"node '{node.Name}' has no {kind} immediate {name}");

    static int IntOf(AinbNode node, string name) => unchecked((int)Input(node, AinbKind.Int, name).Value.Raw);
    static string? StringOf(AinbNode node, string name) => Input(node, AinbKind.String, name).Value.Text;

    static void SetInt(AinbNode node, string name, int value) => Input(node, AinbKind.Int, name).Value.Raw = unchecked((uint)value);

    static void SetBool(AinbNode node, string name, bool value) => Input(node, AinbKind.Bool, name).Value.Raw = value ? 1u : 0u;

    static void SetString(AinbNode node, string name, string value) => Input(node, AinbKind.String, name).Value.Text = value;

    static List<AinbLink> Children(AinbNode node) => node.Links.Where(l => l.Kind == Ainb.LinkChild).ToList();

    static AinbLink Child(AinbNode node, string label) =>
        node.Links.FirstOrDefault(l => l.Kind == Ainb.LinkChild && l.Label == label)
        ?? throw new InvalidDataException($"node '{node.Name}' has no child '{label}'");

    static void ReplaceChild(AinbNode node, int from, int to)
    {
        var link = node.Links.FirstOrDefault(l => l.Kind == Ainb.LinkChild && l.To == from)
            ?? throw new InvalidDataException($"node '{node.Name}' has no child [{from}]");
        link.To = to;
    }

    static void AddChild(AinbNode node, int to)
    {
        var last = node.Links.FindLastIndex(l => l.Kind == Ainb.LinkChild);
        node.Links.Insert(last + 1, new AinbLink { Kind = Ainb.LinkChild, To = to, Label = "", Rest = new() });
    }

    static void SourceFrom(AinbNode node, int source, int param, int queryIndex)
    {
        var input = node.AllInputs.Single(i => i.Node >= 0);
        input.Node = (short)source;
        input.Param = (short)param;
        foreach (var link in node.Links.Where(l => l.Kind == Ainb.LinkInput))
            link.To = source;
        if (queryIndex >= 0)
            node.Preconditions = new() { (uint)queryIndex };
        node.PreconditionAt = null;
    }

    static void Transitions(AinbGraph g, AinbNode node, Func<AinbLink, int?> target)
    {
        var kept = new List<AinbLink>();
        foreach (var link in node.Links)
        {
            if (link.Kind != Ainb.LinkTransition)
            {
                kept.Add(link);
                continue;
            }
            if (target(link) is not { } to)
                continue;
            var command = g.Transitions[(int)link.Rest[0]].Command;
            link.To = to;
            link.Rest[0] = (uint)g.Transition(command);
            kept.Add(link);
        }
        node.Links.Clear();
        node.Links.AddRange(kept);
    }

    static string? CommandOf(AinbGraph g, AinbLink link) => g.Transitions[(int)link.Rest[0]].Command;

    static void EditTab(AinbGraph g, AinbNode closeTemplate, string envSet)
    {
        const string path = ThreadsPath;
        if (g.Filename != "ChallengeLog.module")
            throw new InvalidDataException($"{path} names itself '{g.Filename}'");
        g.Filename = ModuleName;
        foreach (var node in g.Nodes)
        {
            foreach (var input in node.Inputs.GetValueOrDefault(AinbKind.String) ?? new())
                if (input.Value.Text == ThreadsScreen)
                    input.Value.Text = ScreenName;
            foreach (var imm in node.Immediates.GetValueOrDefault(AinbKind.String) ?? new())
                if (imm.Value.Text == ThreadsScreen)
                    imm.Value.Text = ScreenName;
        }
        var n = g.Nodes;
        Expect(n[41], "SeqExecuteGenericDummyAction", path, 41);
        foreach (var i in new[] { 42, 43 })
        {
            if (n[i].Type != 7 || Child(n[i], "True").To != 44)
                throw new InvalidDataException($"{path} node [{i}] is not the R/ZR selector");
            Child(n[i], "True").To = 41;
        }
        Expect(n[40], "SeqOneShotSetCurrentMinusMenuCategory", path, 40);
        if (IntOf(n[40], "Category") != 6)
            throw new InvalidDataException($"{path} node [40] does not step to Key Items");
        SetInt(n[40], "Category", 2);
        if (n[60].Type != 2 || !Children(n[60]).Select(l => l.To).SequenceEqual(new[] { 40, 86, 63, 90, 11 }))
            throw new InvalidDataException($"{path} node [60] is not the L/ZL sequence");
        Expect(n[90], "OpenAppMenuOverlay.module", path, 90);
        if (n[119].Type != 7)
            throw new InvalidDataException($"{path} node [119] is not Map's preset selector");
        ReplaceChild(n[60], 90, 119);
        Expect(n[11], "CloseAllMinusMenuContentScreen.module", path, 11);
        foreach (var flag in new[] { "IsCloseChallengeToImportant", "IsCloseChallengeToMap", "IsCloseImportantToChallenge", "IsCloseMapToChallenge" })
            SetBool(n[11], flag, false);
        foreach (var (category, index) in new[] { (1, 10), (1, 21) })
        {
            Expect(n[index], "SeqOneShotSetCurrentMinusMenuCategory", path, index);
            if (IntOf(n[index], "Category") != category)
                throw new InvalidDataException($"{path} node [{index}] does not set Threads of Time's category");
            SetInt(n[index], "Category", Category);
        }
        Expect(n[48], "SeqExecuteApplyEnvSet", path, 48);
        if (n[19].Type != 3)
            throw new InvalidDataException($"{path} node [19] is not the opening");
        var tapestry = n[19].Links.FindIndex(l => l.Kind == Ainb.LinkChild && l.To == 48);
        if (tapestry < 0)
            throw new InvalidDataException($"{path} node [19] does not apply the tapestry");
        if (StringOf(n[48], "EnvSetName") != "Tapestry")
            throw new InvalidDataException($"{path} node [48] does not apply 'Tapestry'");
        if (envSet.Length > 0)
            SetString(n[48], "EnvSetName", envSet);
        else
            n[19].Links.RemoveAt(tapestry);
        var setCategory = n[19].Links.FindIndex(l => l.Kind == Ainb.LinkChild && l.To == 21);
        var first = n[19].Links.FindIndex(l => l.Kind == Ainb.LinkChild);
        if (setCategory < 0 || n[n[19].Links[first].To].Name != "SeqOneShotOpenScreen")
            throw new InvalidDataException($"{path} node [19] does not open the screen before setting the category");
        var link = n[19].Links[setCategory];
        n[19].Links.RemoveAt(setCategory);
        n[19].Links.Insert(first, link);
        foreach (var parent in new[] { 60, 5, 26 })
        {
            var close = closeTemplate.Copy();
            SetString(close, "ScreenName", ScreenName);
            SetBool(close, "IsDirect", true);
            AddChild(n[parent], g.Add(close));
        }
    }

    static void EditMinus(AinbGraph g)
    {
        const string path = MinusPath;
        var n = g.Nodes;
        if (n[8].Type != 1)
            throw new InvalidDataException($"{path} node [8] is not the category selector");
        if (Children(n[8]).Any(l => l.Rest.Count > 1 && l.Rest[1] == Category))
            throw new InvalidDataException($"{path} already has a case {Category}");
        Expect(n[1], "ChallengeLog.module", path, 1);
        Expect(n[18], "ChallengeLog.module", path, 18);
        Expect(n[2], "SeqOneShotEnd", path, 2);
        Expect(n[10], "SeqOneShotEnd", path, 10);
        Expect(n[14], "SeqQueryGetNonStructGameDataBool", path, 14);
        Expect(n[6], "Map.module", path, 6);
        Expect(n[16], "Map.module", path, 16);
        if (n[15].Type != 7)
            throw new InvalidDataException($"{path} node [15] is not a bool selector");

        var query = n[14].Copy();
        SetString(query, "GameDataFullName", OpenedFlag);
        SetBool(query, "IsDirect", false);
        var q = g.Add(query);
        var queryIndex = g.QueryIndex(q);

        int Module(int template)
        {
            var node = n[template].Copy();
            node.Name = ModuleName;
            Transitions(g, node, link => CommandOf(g, link) switch
            {
                "Next" => null,
                "Prev" => 6,
                _ => link.To
            });
            return g.Add(node);
        }

        var fresh = Module(1);
        var fromMap = Module(18);
        var end = n[10].Copy();
        Transitions(g, end, _ => fresh);
        var e = g.Add(end);
        var gate = n[15].Copy();
        SourceFrom(gate, q, 0, queryIndex);
        Child(gate, "True").To = e;
        Child(gate, "False").To = 2;
        var s = g.Add(gate);
        var first = n[8].Links.FindIndex(l => l.Kind == Ainb.LinkChild);
        n[8].Links.Insert(first, new AinbLink { Kind = Ainb.LinkChild, To = s, Label = "", Rest = new() { 0, Category } });
        foreach (var index in new[] { 6, 16 })
        {
            if (n[index].Links.Any(l => l.Kind == Ainb.LinkTransition && CommandOf(g, l) == "Next"))
                throw new InvalidDataException($"{path} node [{index}] already steps Next");
            n[index].Links.Add(new AinbLink { Kind = Ainb.LinkTransition, To = fromMap, Rest = new() { (uint)g.Transition("Next") } });
        }
        g.Modules.Add(new AinbModule { Path = ModuleName + ".ainb", Category = "Sequence", Count = 1 });
    }

    static void EditMap(AinbGraph g)
    {
        const string path = MapPath;
        var n = g.Nodes;
        if (n[24].Type != 7 || Child(n[24], "False").To != 23 || n[24].AllInputs.Single(i => i.Node >= 0) is not { Node: 4, Param: 14 })
            throw new InvalidDataException($"{path} node [24] is not the ZL selector");
        Expect(n[23], "SeqExecuteGenericDummyAction", path, 23);
        Expect(n[47], "SeqQueryGetNonStructGameDataBool", path, 47);
        if (n[48].Type != 7)
            throw new InvalidDataException($"{path} node [48] is not a bool selector");
        Expect(n[41], "SeqOneShotEnd", path, 41);
        if (n[27].Type != 3 || !Children(n[27]).Select(l => l.To).SequenceEqual(new[] { 56, 38, 57, 64, 77 }))
            throw new InvalidDataException($"{path} node [27] is not the L/ZL step");
        Expect(n[56], "CloseAllMinusMenuContentScreen.module", path, 56);
        Expect(n[38], "SeqOneShotSetCurrentMinusMenuCategory", path, 38);
        Expect(n[57], "SeqOneShotSetUICameraState", path, 57);
        Expect(n[64], "SeqOneShotStartSound", path, 64);
        Expect(n[77], "OpenAppMenuOverlay.module", path, 77);
        if (n[25].Type != 400 || Immediate(n[25], AinbKind.String, "TransitionCommand").Value.Text != "Prev")
            throw new InvalidDataException($"{path} node [25] is not the Prev end");

        var query = n[47].Copy();
        SetString(query, "GameDataFullName", OpenedFlag);
        SetBool(query, "IsDirect", false);
        var q = g.Add(query);
        var queryIndex = g.QueryIndex(q);

        var next = n[25].Copy();
        Immediate(next, AinbKind.String, "TransitionCommand").Value.Text = "Next";
        var stateNext = g.Add(next);
        var close = g.Add(n[56].Copy());
        var category = n[38].Copy();
        SetInt(category, "Category", Category);
        var c = g.Add(category);
        var camera = n[57].Copy();
        SetInt(camera, "UICameraState", 4);
        var cam = g.Add(camera);
        var sound = n[64].Copy();
        SetString(sound, "SLinkKey", "mc_TabToRight");
        var snd = g.Add(sound);
        var preset = n[77].Copy();
        SetInt(preset, "Preset", 0);
        var pre = g.Add(preset);
        var step = n[27].Copy();
        var children = step.Links.Where(l => l.Kind == Ainb.LinkChild).ToList();
        var targets = new[] { close, c, cam, snd, pre };
        for (var i = 0; i < children.Count; i++)
            children[i].To = targets[i];
        Transitions(g, step, _ => stateNext);
        var st = g.Add(step);
        var end = n[41].Copy();
        Transitions(g, end, _ => st);
        var e = g.Add(end);
        var gate = n[48].Copy();
        SourceFrom(gate, q, 0, queryIndex);
        Child(gate, "True").To = e;
        Child(gate, "False").To = 23;
        var gt = g.Add(gate);
        var zr = n[24].Copy();
        SourceFrom(zr, 4, 15, -1);
        Child(zr, "True").To = gt;
        Child(zr, "False").To = 23;
        var z = g.Add(zr);
        var r = n[24].Copy();
        SourceFrom(r, 4, 8, -1);
        Child(r, "True").To = gt;
        Child(r, "False").To = z;
        var rr = g.Add(r);
        Child(n[24], "False").To = rr;
    }

    static List<object?> AddScreen(object? screens)
    {
        var rows = Byml.List(screens) ?? throw new InvalidDataException("the screen table is not a list");
        var list = rows.ToList();
        if (list.Any(r => Byml.Map(r)?.GetValueOrDefault("Name") as string == ScreenName))
            throw new InvalidDataException($"the screen table already has {ScreenName}");
        var template = list.Select(Byml.Map).FirstOrDefault(m => m?.GetValueOrDefault("Name") as string == ThreadsScreen)
            ?? throw new InvalidDataException($"the screen table has no {ThreadsScreen}");
        if (template.GetValueOrDefault("Class") as string != "UIChallengeMenuScreen" || template.GetValueOrDefault("BodyLayoutFile") as string != "ChallengeMenu_01")
            throw new InvalidDataException($"{ThreadsScreen} is not UIChallengeMenuScreen on ChallengeMenu_01");
        var clone = new Dictionary<string, object?>(template, StringComparer.Ordinal)
        {
            ["Name"] = ScreenName,
            ["BodyLayoutFile"] = TabLayout.Name,
            ["ArchiveCategory"] = new List<object?> { TabLayout.Category }
        };
        clone.Remove("Class");
        var at = list.FindIndex(r => string.CompareOrdinal(Byml.Map(r)?.GetValueOrDefault("Name") as string, ScreenName) > 0);
        list.Insert(at < 0 ? list.Count : at, clone);
        return list;
    }

    static void CheckTab(AinbGraph g, string envSet)
    {
        var screens = g.Nodes.SelectMany(n => n.AllInputs.Where(i => i.Name == "ScreenName").Select(i => i.Value.Text)
            .Concat(n.AllImmediates.Where(i => i.Name == "ScreenName").Select(i => i.Value.Text))).ToHashSet(StringComparer.Ordinal);
        if (screens.Any(s => s is null || !AllowedScreens.Contains(s)))
            throw new InvalidDataException("the tab's graph names a screen it may not: " + string.Join(", ", screens.Where(s => s is null || !AllowedScreens.Contains(s))));
        if (g.Nodes.SelectMany(n => n.AllInputs.Concat<object>(n.AllImmediates)).OfType<AinbInput>().Any(i => i.Value.Text == ThreadsScreen))
            throw new InvalidDataException($"the tab's graph still names {ThreadsScreen}");
        var applied = g.Nodes.Where(n => n.Name == "SeqExecuteApplyEnvSet" && g.Nodes.Any(p => p.Links.Any(l => l.Kind == Ainb.LinkChild && l.To == g.Nodes.IndexOf(n))))
            .Select(n => StringOf(n, "EnvSetName")).ToList();
        if (envSet.Length == 0 ? applied.Count > 0 : applied.Count != 1 || applied[0] != envSet)
            throw new InvalidDataException($"the tab's graph applies the env sets [{string.Join(", ", applied)}], not [{envSet}]");
        var closes = g.Nodes.Count(n => n.Name == "SeqOneShotCloseScreen" && n.AllInputs.Any(i => i.Name == "ScreenName" && i.Value.Text == ScreenName));
        if (closes != 3)
            throw new InvalidDataException($"the tab's graph closes its screen on {closes} exits, not 3");
    }

    static void CheckMinus(AinbGraph g)
    {
        var selector = g.Nodes[8];
        var link = selector.Links.FirstOrDefault(l => l.Kind == Ainb.LinkChild && l.Rest.Count > 1 && l.Rest[1] == Category)
            ?? throw new InvalidDataException("the menu has no case 7");
        var gate = g.Nodes[link.To];
        var end = g.Nodes[Child(gate, "True").To];
        var target = end.Links.FirstOrDefault(l => l.Kind == Ainb.LinkTransition)?.To ?? -1;
        if (target < 0 || g.Nodes[target].Name != ModuleName)
            throw new InvalidDataException("the menu's case 7 does not reach the tab");
        if (!g.Modules.Any(m => m.Path == ModuleName + ".ainb"))
            throw new InvalidDataException("the menu does not list the tab's module");
        foreach (var index in new[] { 6, 16 })
            if (!g.Nodes[index].Links.Any(l => l.Kind == Ainb.LinkTransition && CommandOf(g, l) == "Next" && g.Nodes[l.To].Name == ModuleName))
                throw new InvalidDataException($"Map's node [{index}] does not step Next to the tab");
    }

    static void CheckMap(AinbGraph g)
    {
        var first = g.Nodes[Child(g.Nodes[24], "False").To];
        if (first.AllInputs.Single(i => i.Node >= 0) is not { Node: 4, Param: 8 })
            throw new InvalidDataException("Map's R does not follow its ZL");
        var category = g.Nodes.Skip(93).FirstOrDefault(n => n.Name == "SeqOneShotSetCurrentMinusMenuCategory");
        if (category is null || IntOf(category, "Category") != Category)
            throw new InvalidDataException("Map's R does not set category 7");
        if (!g.Nodes.Skip(93).Any(n => n.Type == 400 && Immediate(n, AinbKind.String, "TransitionCommand").Value.Text == "Next"))
            throw new InvalidDataException("Map's R does not end Next");
    }

    static void CheckScreens(object? screens, int expected)
    {
        var rows = Byml.List(screens) ?? throw new InvalidDataException("the written screen table is not a list");
        if (rows.Count != expected)
            throw new InvalidDataException($"the written screen table holds {rows.Count} rows, not {expected}");
        var names = rows.Select(r => Byml.Map(r)?.GetValueOrDefault("Name") as string ?? "").ToList();
        if (!names.SequenceEqual(names.OrderBy(x => x, StringComparer.Ordinal)))
            throw new InvalidDataException("the written screen table is not in name order");
        var row = rows.Select(Byml.Map).Single(m => m?.GetValueOrDefault("Name") as string == ScreenName)!;
        if (row.ContainsKey("Class") || row.GetValueOrDefault("BodyLayoutFile") as string != TabLayout.Name
            || Byml.List(row.GetValueOrDefault("ArchiveCategory")) is not [string category] || category != TabLayout.Category)
            throw new InvalidDataException($"the tab's screen row is not a classless row on {TabLayout.Name} in {TabLayout.Category}");
    }
}
