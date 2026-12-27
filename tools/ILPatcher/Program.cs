using Mono.Cecil;
using Mono.Cecil.Cil;

namespace ILPatcher;

internal static class Program
{
    private const string ApplicationType = "UnityEngine.Application";
    private const string PortPathsType = "PortRuntime.PortPaths";
    private const string PortInputType = "PortRuntime.PortInput";
    private const string PortFsType = "PortRuntime.PortFs";
    private const string PortXmlType = "PortRuntime.PortXml";
    private const int DataManagerFsSiteCount = 9;
    private const int OptionDataFsSiteCount = 4;
    private const string AssemblyCSharp = "Assembly-CSharp.dll";
    private const string AssemblyCSharpFirstpass = "Assembly-CSharp-firstpass.dll";

    // IL call sites, not metadata MemberRefs: the game has one Application
    // MemberRef per getter but many call instructions. Counts guard against
    // the game DLL changing underneath the patch.
    private const int CsStreamingSites = 10;
    private const int CsDataSites = 18;
    private const int FpStreamingSites = 1;

    private static int Main(string[] args)
    {
        try
        {
            if (args.Length == 2 && args[0] == "--verify")
            {
                Verify(args[1]);
                return 0;
            }

            bool forceLogging = true;
            var positional = new List<string>();
            foreach (var arg in args)
            {
                if (arg == "--no-force-log")
                    forceLogging = false;
                else
                    positional.Add(arg);
            }

            if (positional.Count != 3)
            {
                Console.Error.WriteLine("usage: ILPatcher [--no-force-log] <ManagedDir> <OutDir> <PortRuntime.dll>");
                Console.Error.WriteLine("       ILPatcher --verify <OutDir>");
                return 2;
            }

            Patch(positional[0], positional[1], positional[2], forceLogging);
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("ERROR: " + ex.Message);
            return 1;
        }
    }

    private static void Patch(string managedDir, string outDir, string portRuntimePath, bool forceLogging)
    {
        managedDir = Path.GetFullPath(managedDir);
        outDir = Path.GetFullPath(outDir);
        portRuntimePath = Path.GetFullPath(portRuntimePath);

        if (string.Equals(managedDir.TrimEnd('\\', '/'), outDir.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("OutDir must not be the game's ManagedDir");

        Directory.CreateDirectory(outDir);

        var resolver = new DefaultAssemblyResolver();
        resolver.AddSearchDirectory(managedDir);

        using var portAsm = AssemblyDefinition.ReadAssembly(portRuntimePath,
            new ReaderParameters { AssemblyResolver = resolver, ReadWrite = false, InMemory = true });
        var portType = portAsm.MainModule.GetType(PortPathsType)
            ?? throw new InvalidOperationException(PortPathsType + " not found in " + portRuntimePath);

        using (var cs = Load(Path.Combine(managedDir, AssemblyCSharp), resolver))
        {
            var stream = cs.MainModule.ImportReference(FindGetter(portType, "get_StreamingAssetsPath"));
            var data = cs.MainModule.ImportReference(FindGetter(portType, "get_DataPath"));

            int s = ReplaceApplicationCalls(cs.MainModule, "get_streamingAssetsPath", stream);
            int d = ReplaceApplicationCalls(cs.MainModule, "get_dataPath", data);
            Expect(s, CsStreamingSites, AssemblyCSharp + ": get_streamingAssetsPath sites");
            Expect(d, CsDataSites, AssemblyCSharp + ": get_dataPath sites");
            Console.WriteLine($"{AssemblyCSharp}: streamingAssetsPath={s}, dataPath={d}");

            var init = portType.Methods.Single(m => m.Name == "Init" && m.IsStatic && m.Parameters.Count == 0);
            var cfgInit = cs.MainModule.GetType("MAI2System.Config")?.Methods.SingleOrDefault(m => m.Name == "initialize")
                ?? throw new InvalidOperationException("MAI2System.Config::initialize not found");
            cfgInit.Body.GetILProcessor().InsertBefore(cfgInit.Body.Instructions[0],
                Instruction.Create(OpCodes.Call, cs.MainModule.ImportReference(init)));
            // The game wipes the freshly parsed mai2.ini with IniFile.clear(), so every key falls back to cabinet
            // defaults (Target=1 -> Y:/SDEZ paths). maimai-linux RETs clear() at runtime; we drop the one call instead.
            var clears = cfgInit.Body.Instructions.Where(i => i.OpCode == OpCodes.Callvirt && i.Operand is MethodReference r
                && r.Name == "clear" && r.DeclaringType.FullName == "MAI2System.IniFile").ToList();
            Expect(clears.Count, 1, "Config::initialize IniFile.clear() sites");
            clears[0].OpCode = OpCodes.Pop; clears[0].Operand = null;
            Console.WriteLine($"{AssemblyCSharp}: IniFile.clear() removed from MAI2System.Config::initialize");

            var after = cs.MainModule.ImportReference(portType.Methods.Single(m => m.Name == "AfterConfig"));
            var il = cfgInit.Body.GetILProcessor();
            foreach (var ret in cfgInit.Body.Instructions.Where(i => i.OpCode == OpCodes.Ret).ToList())
            {
                // Retarget the ret so branches to it run the diagnostic too.
                ret.OpCode = OpCodes.Ldarg_0; ret.Operand = null;
                il.InsertAfter(ret, Instruction.Create(OpCodes.Ret));
                il.InsertAfter(ret, Instruction.Create(OpCodes.Call, after));
            }
            Console.WriteLine($"{AssemblyCSharp}: PortPaths.Init()/AfterConfig() injected into MAI2System.Config::initialize");

            // Optional bring-up logging: the game disables Unity logging in Awake; pass --no-force-log for release builds.
            if (forceLogging)
            {
                var awake = cs.MainModule.GetType("Main.GameMainObject").Methods.Single(m => m.Name == "Awake");
                var logOff = awake.Body.Instructions.Where(i => i.OpCode == OpCodes.Ldc_I4_0 && i.Next?.Operand is MethodReference r && r.Name == "set_logEnabled").ToList();
                Expect(logOff.Count, 1, "GameMainObject::Awake set_logEnabled(false) sites");
                logOff[0].OpCode = OpCodes.Ldc_I4_1;
                Console.WriteLine($"{AssemblyCSharp}: Unity logging kept enabled");
            }
            else
            {
                Console.WriteLine($"{AssemblyCSharp}: Unity logging left at game default (--no-force-log)");
            }

            // A phone has no opening hours: default closing time (reset on every boot, since the AMDaemon fake has no
            // backup store) becomes "don't close", and the 04:00-07:00 server-maintenance/auto-reboot timer never runs.
            var clearLambda = cs.MainModule.GetType("Manager.BackupClosingTime/BackupClosingTimeRecord/<>c").Methods.Single(m => m.Name == "<clear>b__4_0");
            var dontClose = clearLambda.Body.Instructions.Where(i => i.OpCode == OpCodes.Ldc_I4_0 && i.Next?.Operand is FieldReference f && f.Name == "dontClose").ToList();
            Expect(dontClose.Count, 1, "BackupClosingTimeRecord clear() dontClose=false sites");
            dontClose[0].OpCode = OpCodes.Ldc_I4_1;
            var maintExec = cs.MainModule.GetType("Manager.Operation.MaintenanceTimer").Methods.Single(m => m.Name == "Execute");
            maintExec.Body.GetILProcessor().InsertBefore(maintExec.Body.Instructions[0], Instruction.Create(OpCodes.Ret));
            // Execute normally overwrites the ctor's int.MaxValue sentinels; left alone, RemainingMinutes = (MaxValue+59)/60 overflows to "closed".
            var maintCtor = cs.MainModule.GetType("Manager.Operation.MaintenanceTimer").Methods.Single(m => m.Name == ".ctor");
            var sentinels = maintCtor.Body.Instructions.Where(i => i.OpCode == OpCodes.Ldc_I4 && (int)i.Operand == int.MaxValue).ToList();
            Expect(sentinels.Count, 2, "MaintenanceTimer::.ctor int.MaxValue sentinels");
            foreach (var sentinel in sentinels) sentinel.Operand = 1_000_000_000;
            Console.WriteLine($"{AssemblyCSharp}: closing time defaults to never; MaintenanceTimer disabled");

            // Touch input: feed Android touches into the dummy touch panel each frame, and A1..A8 into the ring buttons.
            var portInput = portAsm.MainModule.GetType(PortInputType)
                ?? throw new InvalidOperationException(PortInputType + " not found in " + portRuntimePath);
            var gmUpdate = cs.MainModule.GetType("Main.GameMain").Methods.Single(m => m.Name == "Update");
            var tpUpdate = gmUpdate.Body.Instructions.Where(i => i.OpCode == OpCodes.Call && i.Operand is MethodReference r
                && r.Name == "UpdateTouchPanel" && r.DeclaringType.FullName == "Manager.InputManager").ToList();
            Expect(tpUpdate.Count, 1, "GameMain::Update InputManager.UpdateTouchPanel() sites");
            gmUpdate.Body.GetILProcessor().InsertBefore(tpUpdate[0],
                Instruction.Create(OpCodes.Call, cs.MainModule.ImportReference(portInput.Methods.Single(m => m.Name == "Update"))));
            var getKey = cs.MainModule.GetType("DebugInput").Methods.Single(m => m.Name == "GetKey");
            Expect(getKey.Body.Instructions.Count, 2, "DebugInput::GetKey stub body (ldc.i4.0; ret) instructions");
            getKey.Body.Instructions.Clear();
            var gk = getKey.Body.GetILProcessor();
            gk.Append(Instruction.Create(OpCodes.Ldarg_0));
            gk.Append(Instruction.Create(OpCodes.Call, cs.MainModule.ImportReference(portInput.Methods.Single(m => m.Name == "GetKey"))));
            gk.Append(Instruction.Create(OpCodes.Ret));
            Console.WriteLine($"{AssemblyCSharp}: PortInput.Update() before UpdateTouchPanel; DebugInput.GetKey -> PortInput.GetKey");

            // Observe the actual lifecycle (queued processes may not be visible yet). Leave the original calls intact.
            var cabinet = portAsm.MainModule.GetType("PortRuntime.Cabinet");
            foreach (var (method, callback) in new[] { ("Update", "OnStart"), ("LateUpdate", "OnRelease") })
            {
                var body = cs.MainModule.GetType("Manager.ProcessManager").Methods.Single(m => m.Name == method).Body;
                var site = body.Instructions.Single(i => i.OpCode == OpCodes.Callvirt && i.Operand is MethodReference r
                    && r.DeclaringType.FullName == "Process.ProcessBase" && r.Name == callback);
                var lifecycle = body.GetILProcessor();
                lifecycle.InsertBefore(site, Instruction.Create(OpCodes.Dup));
                lifecycle.InsertBefore(site, Instruction.Create(OpCodes.Call, cs.MainModule.ImportReference(cabinet.Methods.Single(m => m.Name == callback))));
            }

            // ConfirmEntry treats every ring button EXCEPT its two on-screen choices as an operator
            // hurry-up: tap = -30 s (b__7_1), 200 ms hold = 50x timer speed (b__7_2). On a touch screen
            // each rim touch mirrors to a ring button, so exploring the entry screen craters the timer.
            // A phone has no operator hurry-up; both skip lambdas return false.
            var confirmEntry = cs.MainModule.GetType("Monitor.Entry.Parts.Screens.ConfirmEntry")
                ?? throw new InvalidOperationException("Monitor.Entry.Parts.Screens.ConfirmEntry not found");
            foreach (var lambdaName in new[] { "<StateUpdate>b__7_1", "<StateUpdate>b__7_2" })
            {
                var lambda = confirmEntry.Methods.SingleOrDefault(m => m.Name == lambdaName)
                    ?? throw new InvalidOperationException("ConfirmEntry::" + lambdaName + " not found");
                lambda.Body.Instructions.Clear();
                var lip = lambda.Body.GetILProcessor();
                lip.Append(Instruction.Create(OpCodes.Ldc_I4_0));
                lip.Append(Instruction.Create(OpCodes.Ret));
            }
            Console.WriteLine($"{AssemblyCSharp}: ConfirmEntry unused-button skip (-30 s / fast) disabled");

            // Ring buttons are normally-closed on the cabinet (JvsButtonTable Invert=1): pressed = IsOn ? HasOffNow : true.
            // The fake AMDaemon reports IsOn=false, so every ring button read as held forever (no new presses, auto-repeat).
            // Store invert=false so only PortInput's substitute key drives them (what AquaMai's KeyMap does when IO4 is off).
            var jvsCtor = cs.MainModule.GetType("IO.Jvs/JvsSwitch").Methods.Single(m => m.IsConstructor && !m.IsStatic);
            var invLoads = jvsCtor.Body.Instructions.Where(i => i.OpCode == OpCodes.Ldarg_S && i.Operand is ParameterDefinition p
                && p.Name == "invert" && i.Next.OpCode == OpCodes.Stfld && ((FieldReference)i.Next.Operand).Name == "_invert").ToList();
            Expect(invLoads.Count, 1, "JvsSwitch::.ctor _invert = invert sites");
            jvsCtor.Body.GetILProcessor().Replace(invLoads[0], Instruction.Create(OpCodes.Ldc_I4_0));
            Console.WriteLine($"{AssemblyCSharp}: JvsSwitch invert forced off");

            // Both input paths drop an on/off/on with a one-frame gap as switch noise; PortInput decides that for event touch.
            foreach (var (method, old) in ChatterSites(cs.MainModule))
                method.Body.GetILProcessor().InsertAfter(old,
                    Instruction.Create(OpCodes.Call, cs.MainModule.ImportReference(portInput.Methods.Single(m => m.Name == "Chatter"))));
            Console.WriteLine($"{AssemblyCSharp}: touch/button chatter filters -> PortInput.Chatter");

            // Android paths are case-sensitive; DataManager asks for "partner.xml", "Challenge/" etc. that differ in case
            // from the data (missing partner data crashes ResultProcess.OnStart). Route its directory calls to PortFs.
            var portFs = portAsm.MainModule.GetType(PortFsType)
                ?? throw new InvalidOperationException(PortFsType + " not found in " + portRuntimePath);
            var fsSites = DataManagerFsSites(cs.MainModule, "System.IO.Directory");
            Expect(fsSites.Count, DataManagerFsSiteCount, "DataManager Directory.Exists/GetFiles sites");
            foreach (var site in fsSites)
                site.Operand = cs.MainModule.ImportReference(portFs.Methods.Single(m => m.Name == FsTarget(((MethodReference)site.Operand).Name)));
            Console.WriteLine($"{AssemblyCSharp}: DataManager Directory.Exists/GetFiles -> PortFs (case-insensitive)");

            // The sound, movie and image bundle listings take ~17 s on an SD card. PortFs replays them from PortCache.
            var optionSites = DataManagerFsSites(cs.MainModule, "System.IO.Directory", "Manager.OptionDataManager");
            Expect(optionSites.Count, OptionDataFsSiteCount, "OptionDataManager Directory.Exists/GetFiles sites");
            foreach (var site in optionSites)
                site.Operand = cs.MainModule.ImportReference(portFs.Methods.Single(m => m.Name == FsTarget(((MethodReference)site.Operand).Name)));
            Console.WriteLine($"{AssemblyCSharp}: OptionDataManager Directory.Exists/GetFiles -> PortFs");

            PatchOrVerifyStartup(cs.MainModule, portAsm.MainModule);

            // One XmlSerializer per data file is cheap on the game's Mono BCL (cached) but a full reflection
            // type import per file on IL2CPP's unityaot BCL. Cache it per type.
            var portXml = portAsm.MainModule.GetType(PortXmlType)
                ?? throw new InvalidOperationException(PortXmlType + " not found in " + portRuntimePath);
            var xmlSites = XmlSerializerSites(cs.MainModule, OpCodes.Newobj);
            Expect(xmlSites.Count, 1, "DataManager::Deserialize new XmlSerializer(Type) sites");
            xmlSites[0].OpCode = OpCodes.Call;
            xmlSites[0].Operand = cs.MainModule.ImportReference(portXml.Methods.Single(m => m.Name == "Serializer"));
            Console.WriteLine($"{AssemblyCSharp}: DataManager::Deserialize XmlSerializer -> PortXml.Serializer (cached per type)");

            PatchNetwork(cs.MainModule);

            NormalizePe(cs.MainModule);
            Write(cs, outDir);
            Console.WriteLine($"{AssemblyCSharp}: written as AnyCPU IL-only");
        }

        string firstpassPath = Path.Combine(managedDir, AssemblyCSharpFirstpass);
        if (!File.Exists(firstpassPath))
            throw new FileNotFoundException("missing " + firstpassPath);

        using (var fp = Load(firstpassPath, resolver))
        {
            var stream = fp.MainModule.ImportReference(FindGetter(portType, "get_StreamingAssetsPath"));
            int s = ReplaceApplicationCalls(fp.MainModule, "get_streamingAssetsPath", stream);
            Expect(s, FpStreamingSites, AssemblyCSharpFirstpass + ": get_streamingAssetsPath sites");
            Console.WriteLine($"{AssemblyCSharpFirstpass}: streamingAssetsPath={s}");

            Write(fp, outDir);
        }

        string portName = "PortRuntime.dll";
        string portDest = Path.Combine(outDir, portName);
        if (!string.Equals(Path.GetFullPath(portRuntimePath), portDest, StringComparison.OrdinalIgnoreCase))
            File.Copy(portRuntimePath, portDest, true);
        Console.WriteLine($"copied {portName} -> {outDir}");
    }

    // Both replacements consume the original stack arguments and return the original result type.
    private static void PatchOrVerifyStartup(ModuleDefinition module, ModuleDefinition? port = null)
    {
        Replace("Manager.DataManager", "AddLoadTask", OpCodes.Newobj, "System.Void System.Threading.Thread::.ctor(System.Threading.ThreadStart)",
            "PortRuntime.PortLoad", "CreateWorker", 16);
        Replace("AssetManager", "Initialize", OpCodes.Callvirt, "System.Void AssetBundleManager::LoadAllAssetBundle()",
            "PortRuntime.PortBoot", "LoadBundles", 1);
        Replace("Manager.DataManager", "Deserialize", OpCodes.Callvirt, "System.Void System.Xml.XmlDocument::Load(System.String)",
            "PortRuntime.PortXml", "Load", 1);
        Replace("Manager.DLMusicScoreManager", "ExistsMusicScore", OpCodes.Call, "System.Boolean System.IO.File::Exists(System.String)",
            PortFsType, "ChartExists", 2);
        Replace("AssetBundleManager", "LoadAsset", OpCodes.Callvirt,
            "System.Boolean System.Collections.Generic.Dictionary`2<System.String,UnityEngine.AssetBundle>::ContainsKey(!0)",
            "PortRuntime.PortBoot", "HasBundle", 1);
        Replace("Process.WarningProcess", "OnUpdate", OpCodes.Callvirt, "System.Boolean Monitor.WarningMonitor::IsLogoAnimationEnd()",
            "PortRuntime.PortBoot", "WarningDone", 1);

        // Startup pauses 2 s after four checks so an operator can read the results: three in PowerOnProcess, one in StartupProcess.
        ZeroWait("Process.PowerOnProcess", ".ctor", 2f, 0f, i => i.Next?.Operand is FieldReference f && f.Name == "_waitTime");
        ZeroWait("Process.StartupProcess", "OnUpdate", 2000, 0, i => i.Previous?.Operand is MethodReference r && r.Name == "get_ElapsedMilliseconds");

        void ZeroWait(string type, string method, object original, object zero, Func<Instruction, bool> isWait)
        {
            var waits = module.GetType(type).Methods.Single(m => m.Name == method).Body.Instructions.Where(isWait).ToList();
            if (port != null)
                foreach (var wait in waits.Where(i => original.Equals(i.Operand))) wait.Operand = zero;
            Expect(waits.Count(i => zero.Equals(i.Operand ?? (i.OpCode == OpCodes.Ldc_I4_0 ? 0 : null))), 1, $"{type}::{method} removed 2 s waits");
        }

        void Replace(string type, string method, OpCode op, string original, string target, string name, int count)
        {
            var instructions = module.GetType(type).Methods.Where(m => m.Name == method).SelectMany(m => m.Body.Instructions).ToList();
            var sites = instructions.Where(i => i.OpCode == op && i.Operand is MethodReference r && r.FullName == original).ToList();
            Expect(sites.Count, port == null ? 0 : count, $"{type}::{method} {original} sites");
            if (port != null)
            {
                var hook = module.ImportReference(port.GetType(target).Methods.Single(m => m.Name == name && m.IsStatic));
                foreach (var site in sites) { site.OpCode = OpCodes.Call; site.Operand = hook; }
            }
            Expect(instructions.Count(i => i.OpCode == OpCodes.Call && i.Operand is MethodReference r
                && r.DeclaringType.FullName == target && r.Name == name), count, $"{type}::{method} {name} calls");
        }
    }

    // j. Private-server networking (what AquaMai's FixCheckAuth / Cake hash bypass / restoreCertificateValidation do).
    // Encryption needs nothing here: libCake.so's Encrypt/Decrypt/Obfuscator are identity transforms.
    private static void PatchNetwork(ModuleDefinition module)
    {
        // CheckAuth_Proc: ServerUri = "https://" + Auth.GameServerUri. ALL.Net servers hand out full URLs
        // ("http://host/g/SDEZ/1.65/") and the AMDaemon fake passes them through, so use the URI as-is.
        var checkAuth = module.GetType("Manager.OperationManager").Methods.Single(m => m.Name == "CheckAuth_Proc");
        var concat = SchemeConcatSites(checkAuth);
        Expect(concat.Count, 1, "OperationManager::CheckAuth_Proc \"https://\" + GameServerUri sites");
        var https = concat[0].Previous.Previous;
        https.OpCode = OpCodes.Nop; https.Operand = null;
        concat[0].OpCode = OpCodes.Nop; concat[0].Operand = null;

        // NetHttpClient.Create blanks the URL unless Plugins/Cake.dll hashes to the shipped value (ours is libCake.so),
        // then pins the server certificate. Skip the hash check and keep the platform's normal TLS validation.
        var create = module.GetType("Net.NetHttpClient").Methods.Single(m => m.Name == "Create");
        var trueDll = create.Body.Instructions.Where(i => i.OpCode == OpCodes.Ldsfld && i.Operand is FieldReference f
            && f.Name == "isTrueDll" && i.Next.OpCode == OpCodes.Brtrue_S).ToList();
        Expect(trueDll.Count, 1, "NetHttpClient::Create isTrueDll url-blanking check sites");
        trueDll[0].OpCode = OpCodes.Ldc_I4_1; trueDll[0].Operand = null;
        var pin = create.Body.Instructions.Where(i => i.OpCode == OpCodes.Ldftn && i.Operand is MethodReference r && r.Name == "CheckServerHash").ToList();
        Expect(pin.Count, 1, "NetHttpClient::Create CheckServerHash pinning sites");
        // ldnull; ldftn CheckServerHash; newobj Callback  ->  ldnull; nop; nop  (sets the callback to null)
        pin[0].OpCode = OpCodes.Nop; pin[0].Operand = null;
        pin[0].Next.OpCode = OpCodes.Nop; pin[0].Next.Operand = null;
        Console.WriteLine($"{AssemblyCSharp}: network: CheckAuth keeps server URI scheme; Cake hash check and cert pinning off");
    }

    private static List<Instruction> SchemeConcatSites(MethodDefinition checkAuth) =>
        checkAuth.Body.Instructions.Where(i => i.OpCode == OpCodes.Call && i.Operand is MethodReference r
            && r.Name == "Concat" && i.Previous?.Operand is MethodReference p && p.Name == "get_GameServerUri"
            && i.Previous.Previous?.OpCode == OpCodes.Ldstr && (string)i.Previous.Previous.Operand == "https://").ToList();

    private static AssemblyDefinition Load(string path, IAssemblyResolver resolver)
    {
        return AssemblyDefinition.ReadAssembly(path, new ReaderParameters
        {
            AssemblyResolver = resolver,
            ReadWrite = false,
            InMemory = true
        });
    }

    private static MethodDefinition FindGetter(TypeDefinition type, string name)
    {
        foreach (var m in type.Methods)
        {
            if (m.Name == name && m.IsStatic && m.Parameters.Count == 0 && m.ReturnType.FullName == "System.String")
                return m;
        }
        throw new InvalidOperationException(type.FullName + "." + name + " (static string getter) not found");
    }

    private static int ReplaceApplicationCalls(ModuleDefinition module, string getter, MethodReference replacement)
    {
        int count = 0;
        foreach (var type in AllTypes(module.Types))
        {
            foreach (var method in type.Methods)
            {
                if (!method.HasBody)
                    continue;

                foreach (var ins in method.Body.Instructions)
                {
                    if (ins.OpCode.Code != Code.Call || ins.Operand is not MethodReference target)
                        continue;

                    if (target.DeclaringType.FullName == ApplicationType &&
                        target.Name == getter &&
                        target.Parameters.Count == 0)
                    {
                        ins.Operand = replacement;
                        count++;
                    }
                }
            }
        }
        return count;
    }

    private static void NormalizePe(ModuleDefinition module)
    {
        module.Architecture = TargetArchitecture.I386;
        module.Attributes = (module.Attributes & ~(ModuleAttributes.Required32Bit | ModuleAttributes.Preferred32Bit))
                            | ModuleAttributes.ILOnly;
    }

    private static void Write(AssemblyDefinition assembly, string outDir)
    {
        assembly.Write(Path.Combine(outDir, assembly.Name.Name + ".dll"),
            new WriterParameters { WriteSymbols = false });
    }

    // The one "was on two frames ago" read in each of the game's on/off/on filters.
    private static List<(MethodDefinition, Instruction)> ChatterSites(ModuleDefinition module) =>
        new[] { ("IO.TouchPanel.GameInputLog", "KillOnOffOn", "Old"), ("IO.Jvs/JvsSwitch", "Execute", "_isStateOnOld2") }.Select(t =>
        {
            var method = module.GetType(t.Item1).Methods.Single(m => m.Name == t.Item2);
            var reads = method.Body.Instructions.Where(i => i.OpCode != OpCodes.Stfld && i.Operand is MemberReference r && r.Name == t.Item3).ToList();
            Expect(reads.Count, 1, method.FullName + " " + t.Item3 + " reads");
            return (method, reads[0]);
        }).ToList();

    private static string FsTarget(string name) => name == "Exists" ? "DirectoryExists" : name;

    // Every Directory.Exists / Directory.GetFiles(string, string, SearchOption) call in Manager.DataManager (or `type`).
    private static List<Instruction> DataManagerFsSites(ModuleDefinition module, string declaringType, string type = "Manager.DataManager")
    {
        var dm = module.GetType(type) ?? throw new InvalidOperationException(type + " not found");
        return dm.Methods.Where(m => m.HasBody).SelectMany(m => m.Body.Instructions)
            .Where(i => i.OpCode == OpCodes.Call && i.Operand is MethodReference r && r.DeclaringType.FullName == declaringType
                && (r.Name == FsTarget("Exists") || r.Name == "Exists" || (r.Name == "GetFiles" && r.Parameters.Count == 3)))
            .ToList();
    }

    // new XmlSerializer(Type) in DataManager::Deserialize (Newobj), or its patched PortXml.Serializer(Type) call.
    private static List<Instruction> XmlSerializerSites(ModuleDefinition module, OpCode op)
    {
        var dm = module.GetType("Manager.DataManager") ?? throw new InvalidOperationException("Manager.DataManager not found");
        var de = dm.Methods.Single(m => m.Name == "Deserialize" && m.HasBody);
        return de.Body.Instructions.Where(i => i.OpCode == op && i.Operand is MethodReference r
            && (op == OpCodes.Newobj
                ? r.DeclaringType.FullName == "System.Xml.Serialization.XmlSerializer" && r.Parameters.Count == 1 && r.Parameters[0].ParameterType.FullName == "System.Type"
                : r.DeclaringType.FullName == PortXmlType && r.Name == "Serializer")).ToList();
    }

    private static void Expect(int actual, int expected, string what)
    {
        if (actual != expected)
            throw new InvalidOperationException($"{what}: expected {expected}, found {actual}");
    }

    private static IEnumerable<TypeDefinition> AllTypes(IEnumerable<TypeDefinition> types)
    {
        foreach (var type in types)
        {
            yield return type;
            foreach (var nested in AllTypes(type.NestedTypes))
                yield return nested;
        }
    }

    private static void Verify(string outDir)
    {
        outDir = Path.GetFullPath(outDir);
        if (!Directory.Exists(outDir))
            throw new DirectoryNotFoundException(outDir);

        var resolver = new DefaultAssemblyResolver();
        resolver.AddSearchDirectory(outDir);

        var files = Directory.GetFiles(outDir, "*.dll").OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToArray();
        if (files.Length == 0)
            throw new InvalidOperationException("no DLLs in " + outDir);

        bool sawCs = false, sawFp = false;
        int methods = 0;
        var lines = new List<string>();

        foreach (var file in files)
        {
            string name = Path.GetFileName(file);
            if (name == AssemblyCSharp) sawCs = true;
            if (name == AssemblyCSharpFirstpass) sawFp = true;

            using var module = ModuleDefinition.ReadModule(file, new ReaderParameters
            {
                AssemblyResolver = resolver,
                ReadWrite = false,
                InMemory = true
            });

            int origStream = 0, origData = 0, portStream = 0, portData = 0;

            foreach (var type in AllTypes(module.Types))
            {
                foreach (var method in type.Methods)
                {
                    if (!method.HasBody)
                        continue;

                    // Touching Body/Instructions forces the body to be parsed.
                    foreach (var ins in method.Body.Instructions)
                    {
                        if (ins.OpCode.Code != Code.Call || ins.Operand is not MethodReference mr)
                            continue;

                        if (mr.DeclaringType.FullName == ApplicationType)
                        {
                            if (mr.Name == "get_streamingAssetsPath") origStream++;
                            else if (mr.Name == "get_dataPath") origData++;
                        }
                        else if (mr.DeclaringType.FullName == PortPathsType)
                        {
                            if (mr.Name == "get_StreamingAssetsPath") portStream++;
                            else if (mr.Name == "get_DataPath") portData++;
                        }
                    }
                    methods++;
                }
            }

            lines.Add($"{name}: methods={CountMethods(module)}, unity.streaming={origStream}, unity.data={origData}, port.streaming={portStream}, port.data={portData}");

            if (name == AssemblyCSharp)
            {
                Expect(origStream, 0, AssemblyCSharp + ": remaining get_streamingAssetsPath");
                Expect(origData, 0, AssemblyCSharp + ": remaining get_dataPath");
                Expect(portStream, CsStreamingSites, AssemblyCSharp + ": PortPaths.get_StreamingAssetsPath");
                Expect(portData, CsDataSites, AssemblyCSharp + ": PortPaths.get_DataPath");

                var cfgInit = module.GetType("MAI2System.Config")?.Methods.SingleOrDefault(m => m.Name == "initialize")
                    ?? throw new InvalidOperationException("MAI2System.Config::initialize not found");
                var first = cfgInit.Body.Instructions[0];
                if (first.Operand is not MethodReference fr || fr.DeclaringType.FullName != PortPathsType || fr.Name != "Init")
                    throw new InvalidOperationException("MAI2System.Config::initialize does not start with PortPaths.Init()");
                int remClears = cfgInit.Body.Instructions.Count(i => i.OpCode == OpCodes.Callvirt && i.Operand is MethodReference r
                    && r.Name == "clear" && r.DeclaringType.FullName == "MAI2System.IniFile");
                Expect(remClears, 0, "MAI2System.Config::initialize remaining IniFile.clear() sites");
                foreach (var ret in cfgInit.Body.Instructions.Where(i => i.OpCode == OpCodes.Ret))
                {
                    var prev = ret.Previous;
                    if (prev == null || prev.OpCode != OpCodes.Call || prev.Operand is not MethodReference ar
                        || ar.DeclaringType.FullName != PortPathsType || ar.Name != "AfterConfig")
                        throw new InvalidOperationException("MAI2System.Config::initialize ret is not preceded by PortPaths.AfterConfig()");
                }

                var maintExec = module.GetType("Manager.Operation.MaintenanceTimer")?.Methods.SingleOrDefault(m => m.Name == "Execute")
                    ?? throw new InvalidOperationException("Manager.Operation.MaintenanceTimer::Execute not found");
                if (maintExec.Body.Instructions[0].OpCode != OpCodes.Ret)
                    throw new InvalidOperationException("MaintenanceTimer::Execute does not start with ret");

                var gmUpdate = module.GetType("Main.GameMain")?.Methods.SingleOrDefault(m => m.Name == "Update")
                    ?? throw new InvalidOperationException("Main.GameMain::Update not found");
                var tpUpdate = gmUpdate.Body.Instructions.Where(i => i.OpCode == OpCodes.Call && i.Operand is MethodReference r
                    && r.Name == "UpdateTouchPanel" && r.DeclaringType.FullName == "Manager.InputManager").ToList();
                Expect(tpUpdate.Count, 1, "GameMain::Update InputManager.UpdateTouchPanel() sites");
                var prevTp = tpUpdate[0].Previous;
                if (prevTp == null || prevTp.OpCode != OpCodes.Call || prevTp.Operand is not MethodReference pu
                    || pu.DeclaringType.FullName != PortInputType || pu.Name != "Update")
                    throw new InvalidOperationException("GameMain::Update does not call PortInput.Update() before UpdateTouchPanel()");

                foreach (var callback in new[] { "OnStart", "OnRelease" })
                {
                    var hook = module.GetType("Manager.ProcessManager").Methods.Where(m => m.HasBody).SelectMany(m => m.Body.Instructions)
                        .Single(i => i.OpCode == OpCodes.Call && i.Operand is MethodReference r && r.DeclaringType.FullName == "PortRuntime.Cabinet" && r.Name == callback);
                    if (hook.Previous.OpCode != OpCodes.Dup || hook.Next.Operand is not MethodReference next || next.Name != callback)
                        throw new InvalidOperationException("Invalid cabinet lifecycle hook: " + callback);
                }

                var getKey = module.GetType("DebugInput")?.Methods.SingleOrDefault(m => m.Name == "GetKey")
                    ?? throw new InvalidOperationException("DebugInput::GetKey not found");
                var gkIns = getKey.Body.Instructions;
                Expect(gkIns.Count, 3, "DebugInput::GetKey patched instruction count");
                if (gkIns[0].OpCode != OpCodes.Ldarg_0
                    || gkIns[1].OpCode != OpCodes.Call || gkIns[1].Operand is not MethodReference pk
                    || pk.DeclaringType.FullName != PortInputType || pk.Name != "GetKey"
                    || gkIns[2].OpCode != OpCodes.Ret)
                    throw new InvalidOperationException("DebugInput::GetKey does not delegate to PortInput.GetKey()");

                var confirmEntry = module.GetType("Monitor.Entry.Parts.Screens.ConfirmEntry")
                    ?? throw new InvalidOperationException("Monitor.Entry.Parts.Screens.ConfirmEntry not found");
                foreach (var lambdaName in new[] { "<StateUpdate>b__7_1", "<StateUpdate>b__7_2" })
                {
                    var lambda = confirmEntry.Methods.SingleOrDefault(m => m.Name == lambdaName)
                        ?? throw new InvalidOperationException("ConfirmEntry::" + lambdaName + " not found");
                    var lins = lambda.Body.Instructions;
                    if (lins.Count != 2 || lins[0].OpCode != OpCodes.Ldc_I4_0 || lins[1].OpCode != OpCodes.Ret)
                        throw new InvalidOperationException("ConfirmEntry::" + lambdaName + " is not the patched return-false body");
                }

                var jvsCtor = module.GetType("IO.Jvs/JvsSwitch")?.Methods.SingleOrDefault(m => m.IsConstructor && !m.IsStatic)
                    ?? throw new InvalidOperationException("IO.Jvs/JvsSwitch::.ctor not found");
                if (!jvsCtor.Body.Instructions.Any(i => i.OpCode == OpCodes.Ldc_I4_0 && i.Next?.OpCode == OpCodes.Stfld
                        && ((FieldReference)i.Next.Operand).Name == "_invert"))
                    throw new InvalidOperationException("JvsSwitch::.ctor does not store _invert = false");

                foreach (var (method, old) in ChatterSites(module))
                    if (old.Next?.Operand is not MethodReference ch || ch.DeclaringType.FullName != PortInputType || ch.Name != "Chatter")
                        throw new InvalidOperationException(method.FullName + " chatter filter does not call PortInput.Chatter()");

                Expect(DataManagerFsSites(module, "System.IO.Directory").Count, 0, "DataManager remaining Directory.Exists/GetFiles sites");
                Expect(DataManagerFsSites(module, PortFsType).Count, DataManagerFsSiteCount, "DataManager PortFs sites");
                Expect(DataManagerFsSites(module, "System.IO.Directory", "Manager.OptionDataManager").Count, 0, "OptionDataManager remaining Directory.Exists/GetFiles sites");
                Expect(DataManagerFsSites(module, PortFsType, "Manager.OptionDataManager").Count, OptionDataFsSiteCount, "OptionDataManager PortFs sites");
                PatchOrVerifyStartup(module);
                Expect(XmlSerializerSites(module, OpCodes.Newobj).Count, 0, "DataManager::Deserialize remaining new XmlSerializer(Type)");
                Expect(XmlSerializerSites(module, OpCodes.Call).Count, 1, "DataManager::Deserialize PortXml.Serializer sites");

                var checkAuth = module.GetType("Manager.OperationManager").Methods.Single(m => m.Name == "CheckAuth_Proc");
                if (checkAuth.Body.Instructions.Any(i => i.OpCode == OpCodes.Ldstr && (string)i.Operand == "https://"))
                    throw new InvalidOperationException("OperationManager::CheckAuth_Proc still prepends https://");
                Expect(SchemeConcatSites(checkAuth).Count, 0, "CheckAuth_Proc remaining \"https://\" + GameServerUri sites");
                var create = module.GetType("Net.NetHttpClient").Methods.Single(m => m.Name == "Create");
                if (create.Body.Instructions.Any(i => i.OpCode == OpCodes.Ldsfld && i.Operand is FieldReference f && f.Name == "isTrueDll"))
                    throw new InvalidOperationException("NetHttpClient::Create still checks isTrueDll");
                if (create.Body.Instructions.Any(i => i.Operand is MethodReference r && r.Name == "CheckServerHash"))
                    throw new InvalidOperationException("NetHttpClient::Create still pins certificates (CheckServerHash)");

                var awake = module.GetType("Main.GameMainObject")?.Methods.SingleOrDefault(m => m.Name == "Awake");
                string logState = "unknown";
                if (awake != null)
                {
                    if (awake.Body.Instructions.Any(i => i.OpCode == OpCodes.Ldc_I4_1 && i.Next?.Operand is MethodReference r && r.Name == "set_logEnabled"))
                        logState = "forced";
                    else if (awake.Body.Instructions.Any(i => i.OpCode == OpCodes.Ldc_I4_0 && i.Next?.Operand is MethodReference r && r.Name == "set_logEnabled"))
                        logState = "default";
                }
                lines.Add($"Checks {AssemblyCSharp}: Config.Init/AfterConfig/!clear, MaintenanceTimer=ret, PortInput.Update/GetKey, ConfirmEntry skip lambdas off, JvsSwitch invert off, network (server URI as-is, no Cake hash, no pinning), unity.log={logState}");
            }
            else if (name == AssemblyCSharpFirstpass)
            {
                Expect(origStream, 0, AssemblyCSharpFirstpass + ": remaining get_streamingAssetsPath");
                Expect(portStream, FpStreamingSites, AssemblyCSharpFirstpass + ": PortPaths.get_StreamingAssetsPath");
            }
        }

        if (!sawCs) throw new InvalidOperationException(AssemblyCSharp + " not present in " + outDir);
        if (!sawFp) throw new InvalidOperationException(AssemblyCSharpFirstpass + " not present in " + outDir);

        var pe = ReadPe(Path.Combine(outDir, AssemblyCSharp));
        if (pe.Machine != 0x14c)
            throw new InvalidOperationException($"PE machine: expected 0x14c, found 0x{pe.Machine:x}");
        if ((pe.CorFlags & 0x1) == 0)
            throw new InvalidOperationException("COR20 flags missing ILONLY");
        if ((pe.CorFlags & 0x2) != 0)
            throw new InvalidOperationException("COR20 flags still set Required32Bit");
        if ((pe.CorFlags & 0x10) != 0)
            throw new InvalidOperationException("COR20 flags still set Preferred32Bit");

        foreach (var line in lines)
            Console.WriteLine(line);

        Console.WriteLine($"PE {AssemblyCSharp}: machine=0x{pe.Machine:x}, corflags=0x{pe.CorFlags:x} (ILONLY, AnyCPU)");
        Console.WriteLine($"OK: {files.Length} assemblies loaded, {methods} method bodies read; patches verified. ILVerify not installed, skipped.");
    }

    private static int CountMethods(ModuleDefinition module)
    {
        int n = 0;
        foreach (var type in AllTypes(module.Types))
            n += type.Methods.Count;
        return n;
    }

    private static (ushort Machine, uint CorFlags) ReadPe(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var br = new BinaryReader(fs);

        fs.Position = 0x3C;
        int lfanew = br.ReadInt32();
        fs.Position = lfanew;
        if (br.ReadUInt32() != 0x00004550)
            throw new InvalidDataException("not a PE file: " + path);

        ushort machine = br.ReadUInt16();
        ushort sections = br.ReadUInt16();
        br.ReadUInt32(); // timestamp
        br.ReadUInt32(); // symbol table
        br.ReadUInt32(); // symbols
        ushort optSize = br.ReadUInt16();
        br.ReadUInt16(); // characteristics

        long optStart = lfanew + 24;
        fs.Position = optStart;
        ushort magic = br.ReadUInt16();
        int ddOff = magic == 0x20b ? 112 : 96;

        fs.Position = optStart + ddOff + 14 * 8; // data directory 14 = CLI header
        uint cliRva = br.ReadUInt32();
        br.ReadUInt32(); // size

        long secStart = optStart + optSize;
        long fileOff = -1;
        for (int i = 0; i < sections; i++)
        {
            fs.Position = secStart + i * 40;
            br.ReadBytes(8); // name
            uint vsize = br.ReadUInt32();
            uint va = br.ReadUInt32();
            uint rawSize = br.ReadUInt32();
            uint rawPtr = br.ReadUInt32();

            uint span = Math.Max(vsize, rawSize);
            if (fileOff < 0 && cliRva >= va && cliRva < va + span)
                fileOff = rawPtr + (cliRva - va);
        }

        if (fileOff < 0)
            throw new InvalidDataException("CLI header RVA not mapped: " + path);

        fs.Position = fileOff + 16;
        uint corFlags = br.ReadUInt32();
        return (machine, corFlags);
    }
}
