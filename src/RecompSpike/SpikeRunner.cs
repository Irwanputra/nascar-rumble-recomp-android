using System.Diagnostics;
using System.Reflection;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace RecompSpike;

/// <summary>
/// Go/no-go spike: generate ~6 MB of synthetic C# shaped like static-recomp
/// output (many functions, switch dispatch, struct state), compile it with
/// Roslyn on-device to IL, load it, and execute it under JIT.
/// Contains NO game data of any kind.
/// </summary>
public static class SpikeRunner
{
    public const int FunctionCount = 2000;

    public static async Task<string> RunAsync(string cacheDir, string refAssemblyPath, Action<string> log)
    {
        var sb = new StringBuilder();
        void Line(string s)
        {
            string stamped = $"[{DateTime.Now:HH:mm:ss}] {s}";
            sb.AppendLine(stamped);
            log(stamped);
        }

        Line("=== Recomp Spike 0.1.0 ===");
        Line($"Device ABI: {Android.OS.Build.SupportedAbis?.FirstOrDefault() ?? "?"}");
        Line($"Android: {Android.OS.Build.VERSION.Release} (SDK {Android.OS.Build.VERSION.SdkInt})");
        Line($"Runtime: {System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription}");
        Line($"GC memory before: {Mb(GC.GetTotalMemory(false))} MB, working set: {Mb(WorkingSet())} MB");

        // 1) Generate synthetic source.
        var sw = Stopwatch.StartNew();
        string source = GenerateSource(FunctionCount);
        sw.Stop();
        long sourceBytes = Encoding.UTF8.GetByteCount(source);
        Line($"Generated source: {sourceBytes:N0} bytes ({sourceBytes / 1024.0 / 1024.0:F2} MB), {FunctionCount} functions, in {sw.Elapsed.TotalSeconds:F2} s");

        // 2) Roslyn compile to IL.
        Line("Compiling with Roslyn (this is the slow part, keep app open)...");
        sw.Restart();
        var tree = CSharpSyntaxTree.ParseText(source);
        var refs = new[] { MetadataReference.CreateFromFile(refAssemblyPath) };
        var compilation = CSharpCompilation.Create(
            "SpikeGen",
            new[] { tree },
            refs,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: OptimizationLevel.Release));

        string dllPath = Path.Combine(cacheDir, "SpikeGen.dll");
        Microsoft.CodeAnalysis.Emit.EmitResult result;
        using (var fs = File.Create(dllPath))
        {
            result = await Task.Run(() => compilation.Emit(fs));
        }
        sw.Stop();
        double compileSeconds = sw.Elapsed.TotalSeconds;

        if (!result.Success)
        {
            Line($"COMPILE FAILED after {compileSeconds:F1} s");
            foreach (var d in result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).Take(20))
                Line("  " + d);
            return sb.ToString();
        }

        long dllSize = new FileInfo(dllPath).Length;
        Line($"Roslyn compile OK: {compileSeconds:F1} s, IL dll {dllSize:N0} bytes ({dllSize / 1024.0 / 1024.0:F2} MB)");
        Line($"GC memory after compile: {Mb(GC.GetTotalMemory(false))} MB, working set: {Mb(WorkingSet())} MB");

        // Free the source/compilation before loading, like the real pipeline would.
        source = null!;
        tree = null!;
        compilation = null!;
        GC.Collect();
        Line($"GC memory after collect: {Mb(GC.GetTotalMemory(false))} MB, working set: {Mb(WorkingSet())} MB");

        // 3) Load + first call (JIT).
        sw.Restart();
        byte[] il = await File.ReadAllBytesAsync(dllPath);
        var asm = Assembly.Load(il);
        var entry = asm.GetType("SpikeGen.Entry")!;
        var run = entry.GetMethod("Run")!;
        long checksum = (long)run.Invoke(null, new object[] { 200 })!;
        sw.Stop();
        Line($"Load + first call (JIT): {sw.Elapsed.TotalSeconds:F2} s, checksum={checksum}");

        // 4) Warm benchmark.
        sw.Restart();
        long checksum2 = (long)run.Invoke(null, new object[] { 2000 })!;
        sw.Stop();
        Line($"Warm run x2000: {sw.Elapsed.TotalSeconds:F2} s, checksum={checksum2}");
        Line($"GC memory final: {Mb(GC.GetTotalMemory(false))} MB, working set: {Mb(WorkingSet())} MB");
        Line("=== SPIKE PASS: Roslyn compile + IL load + JIT execution OK ===");
        return sb.ToString();
    }

    private static double Mb(long bytes) => bytes / 1024.0 / 1024.0;

    private static long WorkingSet()
    {
        try { return Process.GetCurrentProcess().WorkingSet64; }
        catch { return -1; }
    }

    /// <summary>Deterministic synthetic recomp-shaped source, ~6 MB at 2000 functions.</summary>
    public static string GenerateSource(int functionCount)
    {
        var sb = new StringBuilder(capacity: 7_000_000);
        sb.AppendLine("using System;");
        sb.AppendLine("namespace SpikeGen {");
        sb.AppendLine("public struct State { public uint[] R; public uint Pc; public uint Hi; public uint Lo; public int Cycles; }");
        sb.AppendLine("public static class Cpu {");
        for (int i = 0; i < functionCount; i++)
        {
            int next = (i + 1) % functionCount;
            sb.AppendLine($"public static uint F{i}(ref State s) {{");
            sb.AppendLine($"  uint a = s.R[{i % 32}] ^ {0x9E3779B9u + (uint)i * 2654435761u}u;");
            sb.AppendLine("  switch (a & 15) {");
            for (int c = 0; c < 16; c++)
            {
                sb.AppendLine($"    case {c}: a = (a << {1 + (c % 13)}) | (a >> {31 - (c % 13)}); a += s.R[{(i + c) % 32}] * {c * 2 + 3}u; a ^= a >> 11; s.Hi = a; break;");
            }
            sb.AppendLine("  }");
            sb.AppendLine($"  s.Lo = a * 2246822519u + s.Pc;");
            sb.AppendLine($"  s.R[{(i * 7) % 32}] = s.Lo ^ (a >> 5);");
            sb.AppendLine($"  s.Pc += {4 + (i % 64) * 4}u;");
            sb.AppendLine("  s.Cycles += 37;");
            sb.AppendLine($"  if ((a & 0xFFFF) == {i}u) return F{next}(ref s) ^ a;");
            sb.AppendLine("  return a ^ s.Lo;");
            sb.AppendLine("}");
        }
        sb.AppendLine("}"); // Cpu
        sb.AppendLine("public static class Entry {");
        sb.AppendLine("  public static long Run(int iterations) {");
        sb.AppendLine("    var s = new State { R = new uint[32], Pc = 0x80010000u };");
        sb.AppendLine("    for (int i = 0; i < 32; i++) s.R[i] = (uint)(i * 1234567 + 89);");
        sb.AppendLine("    long acc = 0;");
        sb.AppendLine("    for (int it = 0; it < iterations; it++) {");
        sb.AppendLine("      switch (it % 8) {");
        for (int c = 0; c < 8; c++)
            sb.AppendLine($"        case {c}: acc += Cpu.F{c * 250 % functionCount}(ref s); break;");
        sb.AppendLine("      }");
        sb.AppendLine("    }");
        sb.AppendLine("    return acc + s.Cycles;");
        sb.AppendLine("  }");
        sb.AppendLine("}");
        sb.AppendLine("}"); // namespace
        return sb.ToString();
    }
}
