using System;
using System.IO;
using System.Reflection;
using System.Text;

namespace ClientIL
{
    /// <summary>
    /// Dumps every method body of the running game to disk, after Mono has had a chance to decrypt it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Static analysis of this client is impossible: the on-disk `Assembly-CSharp.dll` has protected method
    /// bodies (see `tools/ClientInspect/README.md`), so every decompiler — and our own byte scanner — sees noise
    /// where the code should be. Mono, however, must hand the JIT real IL, so `MethodBase.GetMethodBody()`
    /// returns bytes the loader has already processed.
    /// </para>
    /// <para>
    /// Invoked from the injected native shim (`tools/IlProbe`) via `mono_runtime_invoke`. Writes
    /// `il.txt` (`Type::Method HEX`), plus `dumper.log` with counts so a failed run is diagnosable.
    /// Output directory comes from `ELMO_IL_DUMP`, falling back to the path below.
    /// </para>
    /// </remarks>
    public static class Dumper
    {
        private const string DefaultOutput = @"C:\Users\IMMorTal34\AppData\Local\hermes\cache\scratch\il\runtime";

        public static void Run()
        {
            string directory = Environment.GetEnvironmentVariable("ELMO_IL_DUMP");

            if (string.IsNullOrEmpty(directory)) directory = DefaultOutput;

            Directory.CreateDirectory(directory);

            string stamp = DateTime.Now.ToString("HHmmss");
            string logPath = Path.Combine(directory, "dumper-" + stamp + ".log");
            string ilPath = Path.Combine(directory, "il-" + stamp + ".txt");

            using (StreamWriter log = new StreamWriter(logPath, false, Encoding.UTF8))
            {
                try
                {
                    log.WriteLine("start " + DateTime.Now.ToString("s"));
                    log.WriteLine("il output: " + ilPath);

                    int assemblies = 0, types = 0, methods = 0, bodies = 0, failed = 0, skipped = 0;

                    using (StreamWriter il = new StreamWriter(ilPath, false, Encoding.ASCII, 1 << 20))
                    {
                        foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
                        {
                            string name = assembly.GetName().Name ?? "(none)";

                            // Only the game's own code matters; system and Unity assemblies would triple the dump.
                            if (IsSystem(name))
                            {
                                skipped++;
                                continue;
                            }

                            assemblies++;
                            log.WriteLine("assembly " + name);

                            Type[] loaded;

                            try
                            {
                                loaded = assembly.GetTypes();
                            }
                            catch (ReflectionTypeLoadException exception)
                            {
                                loaded = exception.Types;
                            }
                            catch (Exception exception)
                            {
                                log.WriteLine("  GetTypes failed: " + exception.GetType().Name);
                                continue;
                            }

                            foreach (Type type in loaded)
                            {
                                if (type == null) continue;

                                types++;

                                MethodBase[] members;

                                try
                                {
                                    members = type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic |
                                                              BindingFlags.Static | BindingFlags.Instance |
                                                              BindingFlags.DeclaredOnly);

                                    ConstructorInfo[] constructors = type.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic |
                                                                                           BindingFlags.Static | BindingFlags.Instance);
                                    MethodBase[] combined = new MethodBase[members.Length + constructors.Length];
                                    members.CopyTo(combined, 0);
                                    constructors.CopyTo(combined, members.Length);
                                    members = combined;
                                }
                                catch (Exception)
                                {
                                    continue;
                                }

                                foreach (MethodBase method in members)
                                {
                                    methods++;

                                    try
                                    {
                                        MethodBody body = method.GetMethodBody();

                                        if (body == null)
                                        {
                                            failed++;
                                            continue;
                                        }

                                        byte[] code = body.GetILAsByteArray();

                                        if (code == null || code.Length == 0)
                                        {
                                            failed++;
                                            continue;
                                        }

                                        bodies++;
                                        Write(il, type.FullName, method.Name, code);
                                    }
                                    catch (Exception)
                                    {
                                        failed++;
                                    }
                                }
                            }
                        }
                    }

                    log.WriteLine($"assemblies={assemblies} skippedSystem={skipped} types={types} methods={methods} bodies={bodies} noBody={failed}");
                }
                catch (Exception exception)
                {
                    log.WriteLine("FATAL " + exception);
                }
                finally
                {
                    log.WriteLine("done " + DateTime.Now.ToString("s"));
                }
            }
        }

        private static void Write(StreamWriter il, string typeName, string methodName, byte[] code)
        {
            StringBuilder line = new StringBuilder(code.Length * 2 + 64);

            line.Append(typeName).Append("::").Append(methodName).Append(' ');

            for (int i = 0; i < code.Length; i++) line.Append(code[i].ToString("X2"));

            il.WriteLine(line.ToString());
        }

        private static bool IsSystem(string name)
        {
            string[] prefixes =
            [
                "System", "mscorlib", "netstandard", "UnityEngine", "Unity.", "Mono.", "Microsoft.", "Newtonsoft",
                "Google.Protobuf", "LitJson", "Sirenix", "DOTween", "Animancer", "Cinemachine", "XLua", "I18N",
                "ICSharpCode", "JetBrains", "Cysharp", "MessagePack", "nunit", "ExCSS",
            ];

            foreach (string prefix in prefixes)
            {
                if (name.StartsWith(prefix, StringComparison.Ordinal)) return true;
            }

            return false;
        }
    }
}
