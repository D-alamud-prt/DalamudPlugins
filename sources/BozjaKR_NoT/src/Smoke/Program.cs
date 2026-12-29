using System.Numerics;
using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;
using System.Runtime.InteropServices;

var lib = Path.GetFullPath(args[0]);
var dll = Path.GetFullPath(args[1]);
var alc = AssemblyLoadContext.Default;
alc.Resolving += (_, name) => File.Exists(Path.Combine(lib, name.Name + ".dll")) ? alc.LoadFromAssemblyPath(Path.Combine(lib, name.Name + ".dll")) : null;
var assembly = alc.LoadFromAssemblyPath(dll);
var manifest = JsonDocument.Parse(File.ReadAllText(Path.ChangeExtension(dll, "json"))).RootElement;
var entry = assembly.GetTypes().Single(t => t.GetInterfaces().Any(i => i.FullName == "Dalamud.Plugin.IDalamudPlugin"));
var host = entry.GetInterface("IDalamudPlugin")!.Assembly.GetName();
Console.WriteLine(host.FullName);
if (host.Version!.Major != manifest.GetProperty("DalamudApiLevel").GetInt32() ||
    assembly.GetName().Version!.ToString() != manifest.GetProperty("AssemblyVersion").GetString()) throw new InvalidDataException("manifest mismatch");
Console.WriteLine("PASS entry point and manifest");
var displayVersion = entry.GetField("displayVersion", BindingFlags.NonPublic | BindingFlags.Static)?.GetValue(null);
if (!Equals(displayVersion, "v" + Version.Parse(manifest.GetProperty("AssemblyVersion").GetString()!).ToString(3)))
    throw new InvalidDataException("settings version mismatch");
Console.WriteLine($"PASS settings version matches manifest ({displayVersion})");
var ctor = entry.GetConstructors().Single();
var services = ctor.GetParameters().Select(p => Stub.Make(p.ParameterType)).ToArray();
using (var plugin = (IDisposable)ctor.Invoke(services))
{
    if (!Stub.History.Contains("AddHandler") || !Stub.History.Contains("add_Update") || !Stub.History.Contains("add_Draw")) throw new Exception("registration");
    Console.WriteLine("PASS constructor and handler registration");
    if (!Equals(entry.GetMethod("Check", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(plugin, null), true)) throw new Exception("check");
    Stub.Available = false;
    if (!Equals(entry.GetMethod("Check", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(plugin, null), false)) throw new Exception("missing");
    Console.WriteLine("PASS mock IPC present / missing");
    Stub.Available = true;
    const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
    if (!Stub.History.Contains("add_OpenMainUi") || !Stub.History.Contains("add_OpenConfigUi")) throw new Exception("UI handlers");
    var command = entry.GetMethod("Command", flags)!;
    bool IsOpen(string name)
    {
        var win = entry.GetField(name, flags)!.GetValue(plugin)!;
        return (bool)win.GetType().GetProperty("IsOpen")!.GetValue(win)!;
    }
    var tick = entry.GetMethod("Tick", flags)!;
    var main = entry.GetField("mainWindow", flags)!.GetValue(plugin)!;
    var options = entry.GetField("settings", flags)!.GetValue(plugin)!;
    var autoOpen = options.GetType().GetField("OpenConfigOnEntry")!;
    var compact = options.GetType().GetField("Compact")!;
    bool IsCompact() => (bool)entry.GetProperty("Compact", flags)!.GetValue(plugin)!;
    void CloseMain()
    {
        main.GetType().GetProperty("IsOpen")!.SetValue(main, false);
        main.GetType().GetMethod("OnClose")!.Invoke(main, null);
    }
    void Visit(uint zone, bool open, string label)
    {
        Stub.Zone = zone;
        tick.Invoke(plugin, [services[1]]);
        if (IsOpen("mainWindow") != open || IsOpen("configWindow") ||
            (bool)entry.GetField("run", flags)!.GetValue(plugin)! || Stub.Sent.Count != 0)
            throw new Exception(label);
        if (open && (IsCompact() || !(bool)entry.GetField("selectAutoTab", flags)!.GetValue(plugin)!))
            throw new Exception("camp controls not exposed on entry");
        Console.WriteLine("PASS " + label);
    }
    Visit(129, false, "outside supported areas");
    Stub.NoPlayer = true;
    Visit(920, false, "wait for local player");
    Stub.NoPlayer = false;
    Stub.Busy = "BetweenAreas51";
    Visit(920, false, "wait for area transfer");
    Stub.Busy = "WatchingCutscene";
    Visit(920, false, "wait through cutscene");
    Stub.Busy = "";
    Visit(920, true, "open only main panel in southern front with automation idle");
    CloseMain();
    Visit(920, false, "respect manual close");
    Visit(0, false, "temporary unknown territory");
    Visit(920, false, "same-area teleport does not reopen");
    compact.SetValue(options, true);
    Visit(975, true, "show camp selection in Zadnor even with compact preference");
    Visit(920, true, "keep main open across zone change without toggling");
    CloseMain();
    if (!IsCompact() || !(bool)compact.GetValue(options)!) throw new Exception("compact preference lost");
    Console.WriteLine("PASS restore compact preference after closing entry panel");
    compact.SetValue(options, false);
    autoOpen.SetValue(options, false);
    Visit(975, false, "opt out");
    autoOpen.SetValue(options, true);
    Visit(975, false, "enable for next visit");
    Visit(129, false, "exit");
    Visit(975, true, "re-enter");
    CloseMain();
    Stub.LoggedIn = false;
    Visit(975, false, "logout");
    Stub.LoggedIn = true;
    Visit(975, true, "login inside zone");
    CloseMain();
    command.Invoke(plugin, ["config"]);
    if (IsOpen("mainWindow") || !IsOpen("configWindow")) throw new Exception("config");
    command.Invoke(plugin, [""]);
    if (!IsOpen("mainWindow") || (bool)entry.GetField("run", flags)!.GetValue(plugin)!) throw new Exception("main");
    if (!File.Exists(Path.Combine(Path.GetDirectoryName(dll)!, "images", "icon.png")) || !manifest.GetProperty("IconUrl").GetString()!.EndsWith("icon.png")) throw new Exception("icon");
    Console.WriteLine("PASS UI handlers, separate main/config, idle on open, packaged icon and URL");
    var reserve = entry.GetField("reserve", flags)!.GetValue(plugin)!;
    var targetType = entry.GetInterface("IDalamudPlugin")!.Assembly.GetType("Dalamud.Game.ClientState.Objects.Types.IBattleChara")!;
    typeof(MockRoles<>).MakeGenericType(targetType).GetMethod("Verify")!.Invoke(null, [reserve]);
    Console.WriteLine("PASS reserve just two RSR target filters and restore original delegates");
    var start = entry.GetMethod("Start", flags)!;
    var startInSector = entry.GetMethod("StartInSector", flags)!;
    var selected = entry.GetField("selected", flags)!;
    var lockState = entry.GetField("encounter", flags)!.GetValue(plugin)!;
    selected.SetValue(plugin, (ushort)1736);
    lockState.GetType().GetMethod("Keep")!.Invoke(lockState, [true,true,false,100L]);
    var leave = entry.GetMethod("LeaveField", flags)!;
    leave.Invoke(plugin, [16000L,true]);
    if ((ushort)selected.GetValue(plugin)! != 1736) throw new Exception("dropped active skirmish on path failure");
    leave.Invoke(plugin, [17000L,false]);
    if ((ushort)selected.GetValue(plugin)! != 0) throw new Exception("did not release skirmish");
    Console.WriteLine("PASS keep joined skirmish after path failure, release on completion");

    // Exercise the actual client binding against a zeroed, synthetic character.
    var linked = entry.GetMethod("TetheredTo", BindingFlags.Static | BindingFlags.NonPublic)!;
    var npcType = linked.GetParameters()[0].ParameterType;
    var npc = (Stub)Stub.Make(npcType);
    var partner = (Stub)Stub.Make(npcType);
    partner.ObjectId = 0x40001001;
    var chr = Assembly.Load("FFXIVClientStructs").GetType("FFXIVClientStructs.FFXIV.Client.Game.Character.Character")!;
    var vfx = chr.GetField("Vfx")!;
    var tether = vfx.FieldType.GetNestedType("Tether")!;
    static int Offset(FieldInfo field) => field.GetCustomAttribute<FieldOffsetAttribute>()!.Value;
    int slots = Offset(vfx) + Offset(vfx.FieldType.GetField("_tethers", flags)!);
    var buffer = new byte[chr.StructLayoutAttribute!.Size];
    var pin = GCHandle.Alloc(buffer, GCHandleType.Pinned);
    try
    {
        npc.Address = pin.AddrOfPinnedObject();
        bool Connected() => (bool)linked.Invoke(null, [npc,partner])!;
        for (int i = 0; i < 2; i++)
        {
            int slot = slots + i * tether.StructLayoutAttribute!.Size;
            Marshal.WriteInt64(npc.Address, slot + Offset(tether.GetField("TargetId")!), (long)partner.ObjectId);
            if (Connected()) throw new Exception("stale tether");
            Marshal.WriteInt16(npc.Address, slot + Offset(tether.GetField("Id")!), 7);
            if (!Connected()) throw new Exception("missed tether");
            partner.ObjectId++;
            if (Connected()) throw new Exception("unrelated tether");
            Marshal.WriteInt16(npc.Address, slot + Offset(tether.GetField("Id")!), 0);
        }
    }
    finally { pin.Free(); }
    Console.WriteLine("PASS both KR tether slots, cleared link and unrelated target");
    var transfer = entry.GetMethod("ReturnHome", flags)!;
    var idle = entry.GetMethod("MoveAhead", flags)!;
    var pads = assembly.GetType("BozjaKR.Rules")!.GetMethod("Pads")!;
    bool Going() => (bool)entry.GetField("home", flags)!.GetValue(plugin)!;
    foreach (var scenario in new[] {
        (Zone: 975u, Entrance: new Vector3(679.7f,297.29f,660), End: new Vector3(106.4f,300.95f,-130.8f), Id: 3667u),
        (Zone: 920u, Entrance: new Vector3(-202,5.02f,847), End: new Vector3(169.8f,2.95f,192.3f), Id: 3575u) })
    {
        Stub.Zone = scenario.Zone;
        var camps = (Array)pads.Invoke(null, [scenario.Zone])!;
        var destination = camps.GetValue(camps.Length - 1);
        Stub.Transfers.Clear();
        Stub.Walks.Clear();
        var position = scenario.Entrance + new Vector3(20,0,-10);
        void Step(long at) => transfer.Invoke(plugin, [position, at]);
        foreach (var camp in camps)
        {
            int area = (int)camp!.GetType().GetProperty("Area")!.GetValue(camp)!;
            if (area == 0) continue;
            startInSector.Invoke(plugin, [scenario.Zone, camp, area]);
            if (Going() || Stub.Transfers.Count != 0 || Stub.Walks.Count != 0)
                throw new Exception("in-sector start attempted transfer");
        }
        Console.WriteLine($"PASS {scenario.Zone} start in place without travel in sectors 1, 2 and 3");
        startInSector.Invoke(plugin, [scenario.Zone, destination, null]);
        if (Going()) throw new Exception("Return on unknown field location");
        start.Invoke(plugin, [scenario.Zone, destination, true]);
        if (!Going()) throw new Exception("explicit transfer ignored");
        startInSector.Invoke(plugin, [scenario.Zone, destination, scenario.Zone == 920 ? 1 : 0]);
        if (!Going()) throw new Exception("selection did not start transfer");
        Step(100);
        Step(200);
        if (Stub.Walks.Count != 1 || Vector3.Distance(Stub.Walks.Single()[^1], scenario.Entrance) is < 3 or > 4)
            throw new Exception("wrong entrance");
        position = Stub.Walks.Single()[^1];
        Step(1000);
        Stub.LifestreamBusy = true;
        Step(1500);
        if (Stub.Transfers.Count != 0) throw new Exception("busy provider");
        Stub.LifestreamBusy = false;
        Step(2100);
        Step(3100);
        if (!Going() || !Stub.Transfers.SequenceEqual([scenario.Id])) throw new Exception("transfer acceptance is not arrival");
        Stub.Zone = 0; Stub.Busy = "BetweenAreas";
        tick.Invoke(plugin, [services[1]]);
        if (!Going()) throw new Exception("transfer lost during load");
        Stub.Zone = scenario.Zone; Stub.Busy = "";
        position = scenario.End + Vector3.UnitX * 5;
        Step(5000);
        idle.Invoke(plugin, [position, 5100L]);
        var status = (string)entry.GetField("state", flags)!.GetValue(plugin)!;
        if (Going() || !status.Contains("3구역") || !status.Contains("돌발 대기") || Stub.Transfers.Count != 1)
            throw new Exception("wrong waiting state");
        Console.WriteLine($"PASS {scenario.Zone} start > walk > Lifestream {scenario.Id} once > load > sector 3 standby");
        if (scenario.Zone == 975)
        {
            if ((bool)options.GetType().GetField("ExchangeProofs")!.GetValue(options)!)
                throw new Exception("proof exchange must be explicitly enabled");
            var trip = entry.GetField("proofs", flags)!.GetValue(plugin)!;
            object? Trade(string name, params object?[] values) => trip.GetType().GetMethod(name)!.Invoke(trip, values);
            Trade("Start", 5200L);
            position = scenario.End + Vector3.UnitX * 3.4f;
            Step(5300); Step(5800);
            if (!Stub.Transfers.SequenceEqual([3667u, 3664u])) throw new Exception("wrong councilor camp");
            position = scenario.Entrance + Vector3.UnitX * 3.4f;
            Step(8000);
            var finish = entry.GetMethod("FinishExchange", flags)!;
            finish.Invoke(plugin, [0u, 8100L]);
            if (Going()) throw new Exception("return before confirmation");
            Trade("BeginTalk", 1036725u, 42UL, 8400L);
            Trade("Choose", new string[] { "훈장 교환", "전과 인증서 교환" }, "전과 인증서 교환");
            Trade("Confirm", "전과 20,000,000으로 전과 인증서 3장 교환", "전과 인증서", 20_000_000u);
            Trade("Observe", 0u);
            finish.Invoke(plugin, [0u, 9700L]);
            if (!Going()) throw new Exception("missing return to farm area");
            Step(10000); Step(10500);
            position = scenario.End + Vector3.UnitX * 5;
            Step(13000);
            if (Going() || !Stub.Transfers.SequenceEqual([3667u, 3664u, 3667u]))
                throw new Exception("saved destination was not preserved");
            Console.WriteLine("PASS mock proof trip > base 3664 > verified exchange > original camp 3667");
        }
        command.Invoke(plugin, ["stop"]);
    }
    // Full empty-field farm startup without the game client or a saved spot.
    Stub.Zone = 975;
    var rule = assembly.GetType("BozjaKR.SummonChain")!;
    var row = ((Array)rule.GetField("All")!.GetValue(null)!).Cast<object>()
        .Single(c => (uint)rule.GetProperty("Enemy")!.GetValue(c)! == 10163);
    // DispatchProxy does not reproduce Lumina's generic sheet constraints.
    // Supply the display name only. Exercise real route selection and travel.
    var enemyNames = (Dictionary<uint,string>)entry.GetField("enemyNames", flags)!.GetValue(plugin)!;
    enemyNames[10163] = "IV군단 헬다이버";
    var beginFarm = entry.GetMethod("StartFarmInSector", flags)!;
    var session = entry.GetField("activeFarm", flags)!;
    var farmSettings = options.GetType();
    int Get416(object target,string name) => (int)farmSettings.GetField(name)!.GetValue(target)!;
    void Put416(object target,string name,object value) => farmSettings.GetField(name)!.SetValue(target,value);
    bool Defaults416(object target) => Get416(target,"FarmSearchRadius")==50 && Get416(target,"FarmRadius")==30 &&
        Get416(target,"FarmSize")==5 && Get416(target,"FarmSeconds")==15 && Get416(target,"FarmMinHp")==80 &&
        (bool)farmSettings.GetField("FarmRanged")!.GetValue(target)!;
    if (!Defaults416(options)) throw new Exception("pack defaults");
    Console.WriteLine("PASS shipped farm defaults: 50 m scan, 30 m movement, 5 mobs, 15 s, 80% HP, tank ranged tags");
    var upgrade416=farmSettings.GetMethod("UpgradeFarm",flags)!;
    object Legacy416(int count)
    {
        var old = Activator.CreateInstance(farmSettings)!;
        farmSettings.GetProperty("Version")!.SetValue(old,1);
        Put416(old,"FarmSize",count); Put416(old,"FarmRadius",22);
        Put416(old,"FarmSeconds",12); Put416(old,"FarmMinHp",65);
        return old;
    }
    var legacy416=Legacy416(4);
    if (!(bool)upgrade416.Invoke(legacy416,null)! || !Defaults416(legacy416)) throw new Exception("upgrade defaults");
    Put416(legacy416,"FarmRadius",22);
    if ((bool)upgrade416.Invoke(legacy416,null)! || Get416(legacy416,"FarmRadius")!=22) throw new Exception("repeated migration");
    Console.WriteLine("PASS untouched old pull settings upgraded only once");
    var custom416=Legacy416(1);
    Put416(custom416,"ZadnorCamp",3665u); Put416(custom416,"JoinFarmChain",true);
    upgrade416.Invoke(custom416,null);
    if (Get416(custom416,"FarmSize")!=1 || Get416(custom416,"FarmRadius")!=22 ||
        Get416(custom416,"FarmSeconds")!=12 || Get416(custom416,"FarmMinHp")!=65) throw new Exception("custom pull overwritten");
    Put416(custom416,"FarmSearchRadius",100); Put416(custom416,"FarmRanged",false);
    farmSettings.GetMethod("ResetFarmPull",flags)!.Invoke(custom416,null);
    if (!Defaults416(custom416) || !(bool)farmSettings.GetField("JoinFarmChain")!.GetValue(custom416)! ||
        (uint)farmSettings.GetField("ZadnorCamp")!.GetValue(custom416)! != 3665u) throw new Exception("unrelated settings changed");
    Console.WriteLine("PASS custom settings retained, reset limited to gathering options");
    Put416(custom416,"FarmSize",99); Put416(custom416,"FarmSeconds",100);
    Put416(custom416,"FarmMinHp",120); Put416(custom416,"FarmSearchRadius",1001); Put416(custom416,"FarmRadius",56);
    farmSettings.GetMethod("ClampFarm",flags)!.Invoke(custom416,null);
    if (Get416(custom416,"FarmSize")!=20 || Get416(custom416,"FarmSeconds")!=60 || Get416(custom416,"FarmMinHp")!=100 ||
        Get416(custom416,"FarmSearchRadius")!=100 || Get416(custom416,"FarmRadius")!=30) throw new Exception("bounds");
    Console.WriteLine("PASS settings limits including 100m search and independent 30m movement cap");
    var where = farmSettings.GetField("ZadnorCamp")!;
    var chosenFarm = farmSettings.GetMethod("SelectFarm", flags)!;
    var farmField = entry.GetMethod("Field",flags)!;
    var homeCamp = ((Array)pads.Invoke(null,[975u])!).GetValue(1);
    where.SetValue(options,3665u);
    beginFarm.Invoke(plugin,[975u,row,3]);
    if (session.GetValue(plugin) != null) throw new Exception("farm began without selection");
    chosenFarm.Invoke(options,[row,true]);
    Stub.NoGround = true;
    beginFarm.Invoke(plugin,[975u,row,0]);
    if (session.GetValue(plugin) != null || Going()) throw new Exception("patrol started without mesh projection");
    Console.WriteLine("PASS unavailable ground projection does not start a stalled patrol");
    Stub.NoGround = false;
    start.Invoke(plugin,[975u,homeCamp,false]);
    beginFarm.Invoke(plugin,[975u,row,3]);
    if (session.GetValue(plugin) != null) throw new Exception("farm took over automatic mode");
    command.Invoke(plugin,["stop"]);
    beginFarm.Invoke(plugin,[975u,row,0]);
    if (!Going() || session.GetValue(plugin) != row) throw new Exception("no transfer for farm");
    command.Invoke(plugin,["stop"]);
    beginFarm.Invoke(plugin,[975u,row,3]);
    start.Invoke(plugin,[975u,homeCamp,true]);
    if (Going() || session.GetValue(plugin) != row || (uint)where.GetValue(options)! != 3665)
        throw new Exception("farm start or separate camp preference");
    Console.WriteLine("PASS independent automatic/farm starts, no takeover, sector 3 from base or in place");
    farmSettings.GetField("Mount")!.SetValue(options,false);
    Stub.Walks.Clear();
    void FarmStep(Vector3 at, long ms) => farmField.Invoke(plugin,[at,ms]);
    var hrmovir = new Vector3(106.4f,300.95f,-130.8f);
    FarmStep(hrmovir,100); FarmStep(hrmovir,200);
    if (Stub.Walks.Count != 1) throw new Exception("no farm travel from Hrmovir");
    var firstPack = Stub.Walks[0][^1];
    // The nearest northern pack to Hrmovir is X20.34 Y16.48.
    if (Math.Abs(21.5f + firstPack.X*41/2048-20.34f) > .01f ||
        Math.Abs(21.5f + firstPack.Z*41/2048-16.48f) > .01f)
        throw new Exception($"unexpected first pack {firstPack}");
    FarmStep(firstPack,300); FarmStep(firstPack,6400);
    FarmStep(firstPack,7800); FarmStep(firstPack,7900);
    if (Stub.Walks.Count != 2 || Stub.Walks[1][^1] == firstPack) throw new Exception("empty camp did not advance");
    Console.WriteLine("PASS Zadnor Helldiver without saved location, reachable mesh projection and next pack");
    command.Invoke(plugin,["stop"]);
    if (session.GetValue(plugin) != null || (bool)entry.GetField("run", flags)!.GetValue(plugin)!)
        throw new Exception("stop did not clear farm");
    var fixedSpot = hrmovir + new Vector3(50,0,20);
    var spots = (System.Collections.IDictionary)farmSettings.GetField("FarmSpots")!.GetValue(options)!;
    spots.Add((ushort)27,assembly.GetType("BozjaKR.FarmSpot")!.GetMethod("At")!.Invoke(null,[fixedSpot])!);
    Stub.Walks.Clear();
    beginFarm.Invoke(plugin,[975u,row,3]);
    FarmStep(hrmovir,8100); FarmStep(hrmovir,8200);
    FarmStep(fixedSpot,8400); FarmStep(fixedSpot,18000); FarmStep(fixedSpot,21000);
    if (Stub.Walks.Count != 1 || Stub.Walks[0][^1] != fixedSpot) throw new Exception("saved spot overridden");
    command.Invoke(plugin,["stop"]);
    Console.WriteLine("PASS a pinned location overrides automatic patrols and stays fixed when empty");
    if (!(bool)farmSettings.GetField("FarmRally")!.GetValue(options)!) throw new Exception("rally not enabled");
    var extra500=(System.Collections.IDictionary)farmSettings.GetField("ExtraSpots")!.GetValue(options)!;
    var second500=fixedSpot+new Vector3(120,0,0);
    var type500=assembly.GetType("BozjaKR.FarmSpot")!;
    object marker500=type500.GetMethod("At")!.Invoke(null,[second500])!;
    type500.GetField("TargetCount")!.SetValue(marker500,7);
    var sparse500=(System.Collections.IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(type500))!;
    sparse500.Add(marker500); extra500.Add((ushort)27,sparse500);
    beginFarm.Invoke(plugin,[975u,row,3]);
    Stub.Walks.Clear();
    FarmStep(fixedSpot,22000); FarmStep(fixedSpot,28100);
    FarmStep(fixedSpot,29400); FarmStep(fixedSpot,29500);
    if (Stub.Walks.Count!=1 || Stub.Walks[0][^1]!=second500 ||
        (int)entry.GetField("farmGoal",flags)!.GetValue(plugin)! !=7) throw new Exception("saved spot rotation or group goal failed");
    command.Invoke(plugin,["stop"]);
    farmSettings.GetMethod("RemoveSpot",flags)!.Invoke(options,[(ushort)27,0]);
    if (spots[(ushort)27]!=marker500 || extra500.Count!=0) throw new Exception("primary location removal");
    Console.WriteLine("PASS two saved locations rotate after six seconds and load individual group sizes");
    Console.WriteLine("PASS removing first saved location preserves second and rally defaults");
    start.Invoke(plugin,[975u,homeCamp,false]);
    if (session.GetValue(plugin) != null) throw new Exception("farm leaked into automatic");
    command.Invoke(plugin,["stop"]);
    Console.WriteLine("PASS stopping clears the farm session before the next automatic run");
    // Replay the transition through the production selection and movement methods.
    // No game pointers are dereferenced. Fake vnavmesh answers exercise the route retry.
    var zadnorCamp415 = ((Array)pads.Invoke(null,[975u])!).GetValue(3);
    var run415 = entry.GetMethod("RunSkirmishes", flags)!;
    var row415 = run415.GetParameters()[3].ParameterType.GetElementType()!;
    var phase415 = row415.GetProperty("State")!.PropertyType;
    var state415 = entry.GetField("state", flags)!;
    string Status415() => (string)state415.GetValue(plugin)!;
    ushort Active415() => (ushort)selected.GetValue(plugin)!;
    Vector3 Place415(float x,float y) => new((x-21.5f)*2048/41,300,(y-21.5f)*2048/41);
    var start415 = Place415(14.5f,10.4f);
    var mages415 = Place415(20.3f,16.5f);
    var slope415 = Place415(17.2f,13.6f);
    object Event415(ushort id, string phase, int progress, int time) => Activator.CreateInstance(row415,
        [id,Enum.Parse(phase415,phase),id==1738 ? mages415 : start415,35f,progress,time,
            id switch { 1734 => "화려한 첫선", 1738 => "술사대대의 반격", 1741 => "사제의 연",
                _ => throw new ArgumentException("unknown skirmish") }])!;
    void Scan415(long now,Vector3 pos,ushort local,params object[] rows)
    {
        var array = Array.CreateInstance(row415,rows.Length);
        for(int i=0;i<rows.Length;i++) array.SetValue(rows[i],i);
        run415.Invoke(plugin,[pos,now,local,array]);
    }
    start.Invoke(plugin,[975u,zadnorCamp415,false]);
    Stub.Walks.Clear();
    var near500=Event415(1734,"Running",10,360);
    var far500=Event415(1738,"Running",10,360);
    var depart500=start415+new Vector3(110,0,0);
    var setArea602=entry.GetMethod("SetArea",flags)!;
    void Area602(int area,bool enabled) => setArea602.Invoke(plugin,[975u,area,enabled]);
    var south602=Get416(options,"SouthernAreas");
    Area602(2,true);
    startInSector.Invoke(plugin,[975u,zadnorCamp415,2]);
    if (Going() || Get416(options,"ZadnorAreas")!=6 || (uint)where.GetValue(options)! != 3667u)
        throw new Exception("checked sector made an unnecessary return");
    Console.WriteLine("PASS 2+3 starts locally in sector 2 and keeps camp 3667");
    object Live602(ushort id,Vector3 pos) => Activator.CreateInstance(row415,
        [id,Enum.Parse(phase415,"Running"),pos,35f,10,360,"sector test "+id])!;
    var first602=Live602(1717,depart500+new Vector3(45,0,0));
    var second602=Live602(1725,start415);
    Scan415(28000,depart500,0,first602,second602,far500);
    if(Active415()!=1725) throw new Exception("secondary sector not selected "+Status415());
    Console.WriteLine("PASS sector 2 wins over distant sector 3 and unchecked sector 1 is ignored");
    Area602(2,false);
    Scan415(28100,depart500,0,first602,second602,far500);
    if(Active415()!=1738) throw new Exception("unjoined destination not replaced "+Status415());
    Console.WriteLine("PASS removing a sector en route selects a checked event immediately");
    var lock602=entry.GetField("encounter",flags)!.GetValue(plugin)!;
    lock602.GetType().GetMethod("Keep")!.Invoke(lock602,[true,true,false,28150L]);
    Area602(2,true);
    Area602(3,false);
    Scan415(28200,depart500,0,second602,far500);
    if (Active415()!=1738) throw new Exception("abandoned joined sector 3");
    Scan415(28300,depart500,0,second602,Event415(1738,"Ending",100,0));
    if (Active415()!=1725) throw new Exception("failed to switch after 1738 ended");
    Console.WriteLine("PASS finish joined sector 3 before switching to newly selected sector 2");
    Area602(2,false);
    if(Going() || Get416(options,"ZadnorAreas")!=2 || (uint)where.GetValue(options)! != 3666u ||
        Get416(options,"SouthernAreas")!=south602) throw new Exception("return sector selection");
    Console.WriteLine("PASS removing the home sector changes camp without teleporting, preserves other map");
    start.Invoke(plugin,[975u,zadnorCamp415,false]);
    Stub.Walks.Clear();
    Stub.Wide500=start415;
    Scan415(30000,depart500,0,near500,far500);
    Stub.Wide500=null;
    if (Active415()!=1738 || Stub.Walks.Count!=1 || Stub.Walks[0][^1]!=mages415)
        throw new Exception("preview route ranking failed "+Status415());
    var history500=entry.GetField("journal",flags)!.GetValue(plugin)!;
    var lines500=(IEnumerable<string>)history500.GetType().GetProperty("Lines")!.GetValue(history500)!;
    if(!lines500.Any(line=>line.Contains("술사대대의 반격 선택")) || !lines500.Any(line=>line.Contains("미리 확인한 경로")))
        throw new Exception("journal did not report route choice");
    Console.WriteLine("PASS compare mesh distance for two active skirmishes, reuse safe route and log decision");
    Scan415(30100,depart500,0,near500,far500);
    if (Active415()!=1738) throw new Exception("changed selection during travel");
    command.Invoke(plugin,["stop"]);
    start.Invoke(plugin,[975u,zadnorCamp415,false]);
    Stub.Walks.Clear();
    Scan415(30200,depart500,0,near500,far500);
    if (Active415()!=1734 || Stub.Walks.Count!=1 || Stub.Walks[0][^1]!=start415)
        throw new Exception("failed to choose closer route after reset");
    command.Invoke(plugin,["stop"]);
    Console.WriteLine("PASS new session uses fresh previews, single selected route held during travel");
    var ended415 = Event415(1734,"Ending",100,0);
    var active415 = Event415(1738,"Running",8,390);
    start.Invoke(plugin,[975u,zadnorCamp415,false]);
    Stub.Walks.Clear();
    selected.SetValue(plugin,(ushort)1734);
    lockState.GetType().GetMethod("Keep")!.Invoke(lockState,[true,true,false,50L]);
    Scan415(100,start415,1734,ended415,active415);
    if (Stub.Walks.Count != 1 || Stub.Walks[0][^1] != mages415) throw new Exception("ready route was not dispatched immediately");
    Console.WriteLine("PASS 1734 to 1738 movement starts on the first scan with a ready mesh answer");
    Scan415(200,start415,1734,active415);
    if (Active415()!=1738 || Stub.Walks.Count!=1 || Stub.Walks[0][^1]!=mages415 ||
        !Status415().Contains("술사대대의 반격")) throw new Exception("handoff failed "+Status415());
    Console.WriteLine("PASS 1734 화려한 첫선 ending with stale local ID selects live 1738 술사대대의 반격 and dispatches movement");
    command.Invoke(plugin,["stop"]);
    start.Invoke(plugin,[975u,zadnorCamp415,false]);
    Stub.Walks.Clear(); Stub.FailLong=true;
    for(int i=0;i<35 && Stub.Walks.Count==0;i++)
    {
        Scan415(1000+100*i,slope415,0,active415);
        if (Active415()!=1738 || Status415().Contains("돌발 대기")) throw new Exception("lost event on slope");
    }
    if(Stub.Walks.Count!=1 || Vector3.Distance(Stub.Walks[0][^1],slope415) is < 6 or > 30)
        throw new Exception("no short leg "+Status415());
    var reached415 = Stub.Walks[0][^1];
    Stub.FailLong=false;
    var beforeTurn600 = Vector3.Lerp(reached415,slope415,.25f);
    Scan415(4700,beforeTurn600,0,active415);
    int prefetch600 = Stub.GroundQueries;
    if (Stub.Walks.Count != 1) throw new Exception("restart during preview");
    Scan415(5000,reached415,0,active415);
    if (Stub.GroundQueries != prefetch600 || Stub.Walks.Count != 2 || Stub.Walks[1][^1] != mages415)
        throw new Exception("preview not dispatched on reaching short leg");
    Console.WriteLine("PASS 1738 harpy slope prefetch hands off at waypoint without waiting for another query");
    Scan415(5100,reached415,0,active415);
    if (Active415()!=1738 || Stub.Walks.Count!=2 || Stub.Walks[1][^1]!=mages415)
        throw new Exception("did not resume to 1738");
    Console.WriteLine("PASS failed long approaches from Zadnor harpy slope use a short leg then resume 1738");
    leave.Invoke(plugin,[6000L,true]);
    Scan415(7000,slope415,0,active415);
    if (Active415()!=0 || !Status415().Contains("술사대대의 반격") || !Status415().Contains("2초"))
        throw new Exception("retry hidden by idle "+Status415());
    Scan415(9000,slope415,0,active415);
    Scan415(9100,slope415,0,active415);
    if(Active415()!=1738 || Stub.Walks.Count!=3) throw new Exception("retry not issued");
    Console.WriteLine("PASS visible 3s retry replaces hidden 60s exclusion and dispatches another route");
    leave.Invoke(plugin,[9200L,true]);
    command.Invoke(plugin,["stop"]);
    start.Invoke(plugin,[975u,zadnorCamp415,false]);
    Scan415(9300,slope415,0,Event415(1738,"Running",12,32));
    if (Active415()!=0 || !Status415().Contains("32초")) throw new Exception("hidden time filter "+Status415());
    Scan415(9400,slope415,0,Event415(1738,"Running",90,300));
    if (Active415()!=0 || !Status415().Contains("90%")) throw new Exception("hidden progress filter");
    entry.GetField("overrideOnce",flags)!.SetValue(plugin,(ushort)1738);
    Scan415(9500,slope415,0,Event415(1738,"Running",90,300));
    if(Active415()!=1738) throw new Exception("one-shot skip did not take effect");
    command.Invoke(plugin,["stop"]);
    start.Invoke(plugin,[975u,zadnorCamp415,false]);
    var blocked415 = (HashSet<ushort>)farmSettings.GetField("Blocked")!.GetValue(options)!;
    blocked415.Add(1738);
    Scan415(9600,slope415,0,active415);
    if (Active415()!=0 || !Status415().Contains("제외")) throw new Exception("hidden block");
    blocked415.Remove(1738);
    Scan415(9700,slope415,0);
    if(!Status415().Contains("감지 안 됨")) throw new Exception("no empty table diagnosis");
    Scan415(9800,slope415,0,active415);
    if(Active415()!=1738) throw new Exception("no pickup after empty table");
    Console.WriteLine("PASS missing live table distinguished from filters, 1738 picked up immediately on return");

    // Reverse the same corridor, on the same run and without resetting the session.
    var student415 = Event415(1741,"Running",5,425);
    lockState.GetType().GetMethod("Keep")!.Invoke(lockState,[true,true,false,10000L]);
    Stub.Walks.Clear();
    Scan415(10100,mages415,1738,Event415(1738,"Ended",100,0),student415);
    Scan415(10200,mages415,1738,student415);
    if (Active415()!=1741 || Stub.Walks.Count!=1 || Stub.Walks[0][^1]!=start415 ||
        !Status415().Contains("사제의 연")) throw new Exception("return handoff failed "+Status415());
    Console.WriteLine("PASS 1738 술사대대의 반격 to 1741 사제의 연 with no stop/start between events");
    var travel415 = entry.GetField("travel",flags)!.GetValue(plugin)!;
    travel415.GetType().GetMethod("Stop")!.Invoke(travel415,null);
    Stub.Walks.Clear(); Stub.FailLong=true;
    for(int i=0;i<35 && Stub.Walks.Count==0;i++)
    {
        Scan415(11000+100*i,slope415,0,student415);
        if (Active415()!=1741 || Status415().Contains("돌발 대기")) throw new Exception("lost 1741 on slope");
    }
    if(Stub.Walks.Count!=1) throw new Exception("no return leg "+Status415());
    var turn415 = Stub.Walks[0][^1];
    if (Vector3.Distance(turn415,start415)>=Vector3.Distance(slope415,start415))
        throw new Exception("return leg going the wrong way");
    Stub.FailLong=false;
    Scan415(15000,turn415,0,student415);
    Scan415(15100,turn415,0,student415);
    if (Active415()!=1741 || Stub.Walks.Count!=2 || Stub.Walks[1][^1]!=start415)
        throw new Exception("did not resume to 1741");
    Console.WriteLine("PASS harpy-slope path failure on return reaches a closer waypoint then resumes 1741");
    command.Invoke(plugin,["stop"]);
    Console.WriteLine("PASS named progress, time and exclusion diagnostics, one-time selection and fresh restart");

    var rotation = entry.GetField("rotation", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(plugin)!;
    var field = rotation.GetType().GetMethod("Field")!;
    for (int i = 0; i < 600; i++) field.Invoke(rotation, [i % 40 < 34, i * 100L]);
    if (!Stub.Sent.SequenceEqual(new byte[] { 3 })) throw new Exception("Manual toggled");
    if (!Stub.ManualOverride) throw new Exception("missing manual safeguards");
    var ipc = entry.GetField("services", flags)!.GetValue(plugin)!;
    if (!Equals(ipc.GetType().GetMethod("RequestDefense")!.Invoke(ipc, null), true) || !Stub.Defense) throw new Exception("missing defense");
    Console.WriteLine("PASS Manual override flags and separate 3-second DefenseSingle request");
    var set = rotation.GetType().GetMethod("Set")!;
    var ceType417 = assembly.GetType("BozjaKR.Requests")!;
    var ce417 = Activator.CreateInstance(ceType417)!;
    string Decide417(uint seconds,bool fighting) =>
        ceType417.GetMethod("Decide")!.Invoke(ce417,[975u,1,27,false,true,seconds,100L,fighting])!.ToString()!;
    if (Decide417(62,false)!="Enter" || Decide417(11,true)!="None" || Decide417(10,true)!="Enter")
        throw new Exception("shipped CE timings");
    Console.WriteLine("PASS CE immediate outside skirmishes, 10s during an active skirmish");
    var travelType417 = travel415.GetType();
    var go417 = travelType417.GetMethod("Go")!;
    var threatType417 = assembly.GetType("BozjaKR.Threat")!;
    var group417 = (System.Collections.IList)Activator.CreateInstance(go417.GetParameters()[2].ParameterType)!;
    group417.Add(Activator.CreateInstance(threatType417, new Vector3(50,0,0),
        Enum.Parse(assembly.GetType("BozjaKR.Sense")!,"Sound"), 0f, 0f, 2f));
    bool Tick417(long ms) => (bool)go417.Invoke(travel415,
        [Vector3.Zero,new Vector3(100,0,0),group417,16f,ms,false,null,false])!;
    Stub.Walks.Clear();
    Stub.Hold417 = new();
    long elapsed417=0;
    for (;elapsed417<=1000 && Stub.Walks.Count==0;elapsed417+=33)
        if (!Tick417(elapsed417)) throw new Exception("delayed avoid aborted");
    if (elapsed417-33 > 99 || Stub.Walks.Count!=1 || Stub.Walks[0].Count<2 || Stub.Walks[0][^1]!=new Vector3(100,0,0))
        throw new Exception("timed detour not dispatched");
    Stub.Hold417.SetResult([new Vector3(100,0,0)]);
    Stub.Hold417=null;
    if ((bool)travelType417.GetProperty("AnswerReady")!.GetValue(travel415)!) throw new Exception("late avoid still active");
    travelType417.GetMethod("Stop")!.Invoke(travel415,null);
    Console.WriteLine($"PASS delayed vnavmesh avoid, complete detour dispatched in {elapsed417-33} ms at 33ms polls");
    var gate413 = assembly.GetType("BozjaKR.CeAdmission")!.GetMethod("Inside")!;
    var arena413 = new Vector3(-200,0,-580);
    void Visit413(bool battle, Vector3 player)
    {
        bool arrived = (bool)gate413.Invoke(null,[975u,(ushort)27,0,(ushort)27,!battle,battle,false,player,arena413,25f])!;
        set.Invoke(rotation, [Enum.Parse(set.GetParameters()[0].ParameterType, arrived ? "Auto" : "Off")]);
    }
    for (int i = 0; i < 100; i++) Visit413(false, Vector3.Zero);
    Visit413(true,Vector3.Zero);
    if (!Stub.Sent.SequenceEqual(new byte[] { 3, 0 })) throw new Exception("Auto before verified entry");
    Console.WriteLine("PASS field Manual to Off during CE wait, no Auto outside the arena");
    Visit413(false,arena413);
    if (!Stub.Sent.SequenceEqual(new byte[] { 3, 0, 1 })) throw new Exception("Auto delayed until battle");
    Console.WriteLine("PASS immediate Auto at verified warmup arrival");
    for (int i = 0; i < 300; i++) Visit413(true,arena413);
    Visit413(true,Vector3.Zero);
    if (!Stub.Sent.SequenceEqual(new byte[] { 3, 0, 1, 0 })) throw new Exception("Auto did not stop after leaving CE");
    Console.WriteLine("PASS one Auto from warmup through battle, Off outside before plugin disposal");
    Console.WriteLine("PASS 600 mock field ticks and 300 mock CE ticks");
}
if (!Stub.History.Contains("remove_OpenMainUi") || !Stub.History.Contains("remove_OpenConfigUi") || !Stub.History.Contains("RemoveHandler") || !Stub.History.Contains("remove_Update") || !Stub.History.Contains("remove_Draw")) throw new Exception("disposal");
Console.WriteLine("PASS handler removal");
if (!Stub.Sent.SequenceEqual(new byte[] { 3, 0, 1, 0 })) throw new Exception("bad RSR mode sequence");
Console.WriteLine("PASS mock RSR IPC bytes: " + string.Join(", ", Stub.Sent));

public class Stub : DispatchProxy
{
    public nint Address;
    public ulong ObjectId;
    public static List<byte> Sent = new();
    public static bool ManualOverride, Defense;
    public static bool Available = true;
    string? channel;
    public static bool LifestreamBusy;
    public static List<uint> Transfers = [];
    public static List<List<Vector3>> Walks = [];
    public static bool NoGround, FailLong;
    public static int GroundQueries;
    public static Vector3? Wide500;
    public static TaskCompletionSource<List<Vector3>>? Hold417;
    public static uint Zone;
    public static string Busy = "";
    public static bool LoggedIn = true, NoPlayer;
    public static HashSet<string> History = new();
    public static object Make(Type t) => Create(t, typeof(Stub));
    protected override object? Invoke(MethodInfo? m, object?[]? args)
    {
        History.Add(m!.Name);
        if (NoGround && m.Name == "get_HasFunction" && channel == "vnavmesh.Query.Mesh.NearestPointReachable") return false;
        if (m.Name == "MoveNext") return false;
        if (m.Name == "GetIpcSubscriber")
        {
            var proxy = (Stub)Make(m.ReturnType);
            proxy.channel = args![0] as string;
            return proxy;
        }
        if (m.Name == "InvokeFunc")
        {
            if (channel == "Lifestream.IsBusy") return LifestreamBusy;
            if (channel == "Lifestream.AethernetTeleportByPlaceNameId") { Transfers.Add((uint)args![0]!); return true; }
            if (channel == "vnavmesh.Query.Mesh.NearestPointReachable") return (Vector3)args![0]!;
            if (channel == "vnavmesh.Nav.PathfindAvoid" && Hold417 != null) return Hold417.Task;
            if (channel == "vnavmesh.Nav.Pathfind") ++GroundQueries;
            if (channel == "vnavmesh.Nav.Pathfind" && Wide500 is Vector3 wide && (Vector3)args![1]! == wide)
                return Task.FromResult(new List<Vector3> { wide+Vector3.UnitZ*550,wide });
            if (channel == "vnavmesh.Nav.Pathfind" && FailLong && Vector3.Distance((Vector3)args![0]!, (Vector3)args[1]!) > 70)
                return Task.FromResult(new List<Vector3>());
            if (channel == "vnavmesh.Nav.Pathfind") return Task.FromResult(new List<Vector3> { (Vector3)args![1]! });
        }
        if (m.Name == "InvokeAction" && channel == "vnavmesh.Path.MoveTo") Walks.Add((List<Vector3>)args![0]!);
        if (m.Name == "get_Address") return Address;
        if (m.Name == "get_GameObjectId") return ObjectId;
        if (m.Name == "get_TerritoryType") return Zone;
        if (m.Name == "get_IsLoggedIn") return LoggedIn;
        if (m.Name == "get_LocalPlayer" && NoPlayer) return null;
        if (m.Name == "get_Item" && m.ReturnType == typeof(bool)) return args?[0]?.ToString() == Busy;
        if (m.Name == "InvokeAction" && args is { Length: > 0 } && args[0] is byte value)
        {
            if (args.Length == 2) Defense = value == 4 && Equals(args[1], 3f);
            else
            {
                if (args.Length == 5) ManualOverride = args.Cast<byte>().SequenceEqual(new byte[] { 3, 0, 1, 1, 0 });
                Sent.Add(value);
            }
        }
        var t = m.ReturnType;
        if (t == typeof(void)) return null;
        if (t == typeof(bool)) return Available;
        if (t.IsInterface) return Make(t);
        return t.IsValueType ? Activator.CreateInstance(t) : null;
    }
}

public class MockRoles<T>
{
    public class Skill(uint id)
    {
        public uint ID => id;
        public Skill Setting => this;
        public Func<T, bool> CanTarget { get; set; } = _ => true;
    }
    public Skill[] AllBaseActions { get; } = [new(7538),new(7540),new(142)];
    public static void Verify(object reserve)
    {
        var roles = new MockRoles<T>();
        var before = roles.AllBaseActions.Select(s => s.CanTarget).ToArray();
        var bind = reserve.GetType().GetMethod("Bind", BindingFlags.NonPublic | BindingFlags.Instance)!;
        for (int i = 0; i < 2; ++i) bind.Invoke(reserve, [roles]);
        if (!roles.AllBaseActions.Select(s => s.CanTarget(default!)).SequenceEqual([false,false,true]))
            throw new Exception("RSR role filter");
        reserve.GetType().GetMethod("Release")!.Invoke(reserve, null);
        if (!roles.AllBaseActions.Select(s => s.CanTarget).SequenceEqual(before))
            throw new Exception("RSR filter restoration");
    }
}
