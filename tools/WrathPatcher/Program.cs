// Wrath Combo 패치 도구 — 보즈야 옵션을 힐러·딜러도 쓰게 하기
//
// 문제: Bozja.TryGetBozjaAction() 은 switch (GetRoleFromJob(Player.Job)) 로 역할을 나누는데
//       case JobRole.Tank 에만 내용이 있고 힐러·딜러 case 는 비어 있다(원본 주석: "TODO: implement rest when somebody cares").
//       그래서 "보즈야 탱커" 옵션을 켜도 탱커가 아니면 아무 기술도 안 쓴다.
//
// 수정 1 (WrathCombo.dll): 그 메서드 안의 GetRoleFromJob(...) 호출 결과를 버리고 JobRole.Tank 를 넣는다.
//       → 직업과 상관없이 탱커 분기(= 보즈야 옵션 전체)가 실행된다. 다른 곳의 GetRoleFromJob 은 그대로다.
// 수정 2 (ko/WrathCombo.resources.dll, 선택): 옵션 이름 "보즈야 탱커"와 설명을 모든 역할용으로 바꾼다.
//
// 사용: dotnet run --project tools/WrathPatcher -- <입력 WrathCombo.dll> <출력 WrathCombo.dll> [<입력 ko 리소스 dll> <출력 ko 리소스 dll>]
using System.Collections;
using System.Resources;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Mono.Cecil.Rocks;

if (args.Length != 2 && args.Length != 4)
{
    Console.Error.WriteLine("사용법: WrathPatcher <입력.dll> <출력.dll> [<입력 ko 리소스.dll> <출력 ko 리소스.dll>]");
    return 2;
}

var resolver = new DefaultAssemblyResolver();
resolver.AddSearchDirectory(Path.GetDirectoryName(Path.GetFullPath(args[0]))!);
foreach (var dir in (Environment.GetEnvironmentVariable("WRATH_REF_DIRS") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
    foreach (var sub in Directory.EnumerateDirectories(dir, "*", SearchOption.AllDirectories).Prepend(dir))
        resolver.AddSearchDirectory(sub);

// ---------------- 수정 1: WrathCombo.dll ----------------
using (var asm = AssemblyDefinition.ReadAssembly(args[0], new ReaderParameters { ReadSymbols = false, InMemory = true, AssemblyResolver = resolver }))
{
    var module = asm.MainModule;
    var bozja = module.Types.FirstOrDefault(t => t.FullName == "WrathCombo.Combos.PvE.Bozja");
    var method = bozja?.Methods.FirstOrDefault(m => m.Name == "TryGetBozjaAction" && m.HasBody);
    if (method is null)
    {
        Console.Error.WriteLine("!! WrathCombo.Combos.PvE.Bozja::TryGetBozjaAction 을 찾지 못함 — Wrath Combo 코드가 바뀌었을 수 있음");
        return 1;
    }

    var il = method.Body.Instructions;
    var calls = il.Where(i => (i.OpCode == OpCodes.Call || i.OpCode == OpCodes.Callvirt)
                              && i.Operand is MethodReference m && m.Name == "GetRoleFromJob").ToList();
    if (calls.Count != 1)
    {
        Console.Error.WriteLine($"!! TryGetBozjaAction 안의 GetRoleFromJob 호출이 정확히 1개여야 하는데 {calls.Count}개 — 코드가 바뀌었을 수 있음");
        return 1;
    }

    var call = calls[0];
    var roleType = ((MethodReference)call.Operand).ReturnType.Resolve();
    var tankField = roleType?.Fields.FirstOrDefault(f => f.Name == "Tank" && f.HasConstant);
    if (tankField is null)
    {
        Console.Error.WriteLine("!! JobRole.Tank 값을 찾지 못함");
        return 1;
    }
    var tank = Convert.ToInt32(tankField.Constant);

    var next = call.Next;
    if (next?.OpCode == OpCodes.Pop)
    {
        Console.WriteLine("이미 패치됨: Bozja::TryGetBozjaAction");
    }
    else
    {
        var proc = method.Body.GetILProcessor();
        var ldTank = proc.Create(OpCodes.Ldc_I4, tank);
        proc.InsertAfter(call, ldTank);
        proc.InsertAfter(call, proc.Create(OpCodes.Pop));
        Console.WriteLine($"패치함: Bozja::TryGetBozjaAction — GetRoleFromJob 결과를 JobRole.Tank({tank})로 고정");
    }

    // 수정 1-2: Bozja.IsInBozja 가 델루브룸 레기나이(일반·영웅)에서 false 인 문제
    //   원본: TerritoryIntendedUse == Bozja && (IsInFieldOperations || IsInFieldRaids)
    //   델루브룸 레기나이는 지역 용도가 Bozja(48)가 아니라 대규모 레이드(52/53)라서 앞 조건에서 걸린다.
    //   → 맨 앞에 "IsInFieldRaids 면 바로 true" 를 끼워 넣어 IsInFieldRaids || 원본 으로 만든다.
    //   (ECommons 는 델루브룸·라쿠스 리토레 성채·달리아다를 FieldRaid 로 판정한다.
    //    다른 대규모 레이드에서도 true 가 되지만 거기엔 로스트 액션이 없어 ActionReady 에서 걸러진다.)
    var getter = bozja!.Properties.FirstOrDefault(p => p.Name == "IsInBozja")?.GetMethod;
    if (getter is null || !getter.HasBody)
    {
        Console.Error.WriteLine("!! Bozja.IsInBozja 를 찾지 못함");
        return 1;
    }
    var gil = getter.Body.Instructions;
    var fieldRaidCall = gil.FirstOrDefault(i => i.OpCode == OpCodes.Call && i.Operand is MethodReference m && m.Name == "get_IsInFieldRaids");
    if (fieldRaidCall is null)
    {
        Console.Error.WriteLine("!! IsInBozja 안에서 IsInFieldRaids 호출을 찾지 못함");
        return 1;
    }
    if (gil.Count >= 4 && gil[0].OpCode == OpCodes.Call && gil[0].Operand == fieldRaidCall.Operand
        && (gil[1].OpCode == OpCodes.Brfalse || gil[1].OpCode == OpCodes.Brfalse_S))
    {
        Console.WriteLine("이미 패치됨: Bozja::get_IsInBozja");
    }
    else
    {
        var gproc = getter.Body.GetILProcessor();
        getter.Body.SimplifyMacros();
        var first = gil[0];
        gproc.InsertBefore(first, gproc.Create(OpCodes.Call, (MethodReference)fieldRaidCall.Operand));
        gproc.InsertBefore(first, gproc.Create(OpCodes.Brfalse, first));
        gproc.InsertBefore(first, gproc.Create(OpCodes.Ldc_I4_1));
        gproc.InsertBefore(first, gproc.Create(OpCodes.Ret));
        getter.Body.OptimizeMacros();
        Console.WriteLine("패치함: Bozja::get_IsInBozja — IsInFieldRaids || 원본 조건");
        foreach (var i in gil)
            Console.WriteLine($"    {i}");
    }

    asm.Write(args[1]);
    Console.WriteLine($"저장: {args[1]}");
}

// ---------------- 수정 2: ko 리소스 (실패해도 본 패치는 유지) ----------------
if (args.Length == 4)
{
    try
    {
        var replace = new Dictionary<string, string>
        {
            ["Bozja_Tank_Name"] = "보즈야 (모든 역할)",
            ["Bozja_Tank_Desc"] = "보즈야 기술을 연계에 추가합니다. 탱커·힐러·딜러 모두 적용됩니다. (D-alamud-prt 패치)",
        };
        using var sat = AssemblyDefinition.ReadAssembly(args[2], new ReaderParameters { ReadSymbols = false, InMemory = true, AssemblyResolver = resolver });
        var res = sat.MainModule.Resources.OfType<EmbeddedResource>()
            .FirstOrDefault(r => r.Name.EndsWith("CustomComboPresets.ko.resources", StringComparison.Ordinal));
        if (res is null)
            throw new InvalidOperationException("CustomComboPresets.ko.resources 없음");

        var entries = new List<(string Key, object? Value)>();
        using (var reader = new ResourceReader(res.GetResourceStream()))
            foreach (DictionaryEntry e in reader)
                entries.Add(((string)e.Key, e.Value));
        if (entries.Any(e => e.Value is not string))
            throw new InvalidOperationException("문자열이 아닌 항목이 있어 다시 쓰지 않음");

        int changed = 0;
        var ms = new MemoryStream();
        using (var writer = new ResourceWriter(ms))
        {
            foreach (var (key, value) in entries)
            {
                if (replace.TryGetValue(key, out var v)) { changed++; writer.AddResource(key, v); }
                else writer.AddResource(key, (string)value!);
            }
            writer.Generate();
            var bytes = ms.ToArray();
            var idx = sat.MainModule.Resources.IndexOf(res);
            sat.MainModule.Resources[idx] = new EmbeddedResource(res.Name, res.Attributes, bytes);
        }
        sat.Write(args[3]);
        Console.WriteLine($"ko 리소스: {changed}개 문구 변경 → {args[3]}");
    }
    catch (Exception ex)
    {
        Console.WriteLine($"ko 리소스 패치 건너뜀(기능 패치는 적용됨): {ex.Message}");
        File.Copy(args[2], args[3], true);
    }
}

return 0;
