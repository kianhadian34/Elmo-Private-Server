using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;

namespace ElmoSimulator.ClientInspect;

/// <summary>
/// Finds which types in a Unity client assembly use a given member, text or constant.
/// </summary>
/// <remarks>
/// <para>
/// ILSpy cannot read this client: `Assembly-CSharp.dll` (3.0.5400) contains deliberately corrupt method
/// bodies and every shipping decompiler treats one bad body as fatal for the whole assembly —
/// `ilspycmd -p` (project), `ilspycmd -il` (IL) and `-t` (single type) all abort with
/// `BadImageFormatException: Read out of bounds` after writing a few kilobytes.
/// </para>
/// <para>
/// This walks the metadata itself instead: method bodies are read one at a time and a body that fails to parse
/// is skipped, so a corrupted neighbour cannot hide the rest of the assembly. Metadata (which method belongs to
/// which type, what a token points at) does not need the bodies, so the picture stays complete even when some
/// code cannot be decoded.
/// </para>
/// <para>
/// Usage:
/// <code>
/// dotnet run --project tools/ClientInspect -- --assembly &lt;dll&gt; --uses SquadTalentGroupData --string 8763
/// </code>
/// Output is grouped by declaring type, best candidates first, so the next step is a targeted
/// <c>ilspycmd -t &lt;TypeName&gt; &lt;dll&gt;</c> on a type that is unlikely to be corrupt.
/// </para>
/// </remarks>
public static class Program
{
    /// <summary>Opcode → (operand kind, operand size in bytes) for the single- and two-byte opcode space.</summary>
    private static readonly Dictionary<ushort, (OperandType Kind, int Size)> Opcodes = BuildOpcodeTable();

    public static int Main(string[] args)
    {
        string? assemblyPath = null;
        List<string> wantedTypes = [];
        List<string> wantedStrings = [];
        List<long> wantedInts = [];
        int maxTypes = 40;

        string? dumpType = null;
        bool xorProbe = false;
        List<string> signatureTypes = [];
        string? constsType = null;

        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--assembly" when i + 1 < args.Length: assemblyPath = args[++i]; break;
                case "--uses" when i + 1 < args.Length: wantedTypes.Add(args[++i]); break;
                case "--string" when i + 1 < args.Length: wantedStrings.Add(args[++i]); break;
                case "--int" when i + 1 < args.Length: wantedInts.Add(long.Parse(args[++i])); break;
                case "--max" when i + 1 < args.Length: maxTypes = int.Parse(args[++i]); break;
                case "--dump-type" when i + 1 < args.Length: dumpType = args[++i]; break;
                case "--xor-probe": xorProbe = true; break;
                case "--sig" when i + 1 < args.Length: signatureTypes.Add(args[++i]); break;
                case "--consts" when i + 1 < args.Length: constsType = args[++i]; break;
                case "-h":
                case "--help":
                    PrintUsage();
                    return 0;
                default:
                    Console.Error.WriteLine($"unknown argument: {args[i]}");
                    PrintUsage();
                    return 2;
            }
        }

        if (assemblyPath is null || (!xorProbe && dumpType is null && constsType is null && signatureTypes.Count == 0 && wantedTypes.Count == 0 && wantedStrings.Count == 0 && wantedInts.Count == 0))
        {
            PrintUsage();
            return 2;
        }

        if (!File.Exists(assemblyPath))
        {
            Console.Error.WriteLine($"assembly not found: {assemblyPath}");
            return 2;
        }

        Console.WriteLine($"assembly : {assemblyPath}");
        Console.WriteLine($"looking for type refs : {string.Join(", ", wantedTypes)}");
        Console.WriteLine($"looking for strings   : {string.Join(", ", wantedStrings.Select(s => '"' + s + '"'))}");
        Console.WriteLine($"looking for constants : {string.Join(", ", wantedInts)}");
        Console.WriteLine();

        using FileStream stream = File.OpenRead(assemblyPath);
        using PEReader pe = new(stream);

        MetadataReader md = pe.GetMetadataReader();

        if (constsType is not null)
        {
            DumpConstants(md, constsType);
            return 0;
        }

        if (dumpType is not null)
        {
            DumpType(pe, md, dumpType);
            return 0;
        }

        if (xorProbe)
        {
            XorProbe(pe, md);
            return 0;
        }

        if (signatureTypes.Count > 0)
        {
            ScanSignatures(md, signatureTypes);
            return 0;
        }

        Dictionary<string, TypeHits> byType = new(StringComparer.Ordinal);
        int methodsWithBody = 0;
        int methodsUnreadable = 0;
        int opcodesSeen = 0;
        int tokensSeen = 0;
        int tokensResolved = 0;
        int bodiesAbortedEarly = 0;
        ScanStats stats = new();

        foreach (TypeDefinitionHandle typeHandle in md.TypeDefinitions)
        {
            TypeDefinition type = md.GetTypeDefinition(typeHandle);
            string typeName = FullName(md, typeHandle);

            foreach (MethodDefinitionHandle methodHandle in type.GetMethods())
            {
                MethodDefinition method = md.GetMethodDefinition(methodHandle);

                if (method.RelativeVirtualAddress == 0) continue;

                byte[]? il;

                try
                {
                    il = pe.GetMethodBody(method.RelativeVirtualAddress).GetILBytes();
                }
                catch (Exception exception) when (exception is BadImageFormatException or InvalidOperationException or ArgumentOutOfRangeException)
                {
                    // Deliberately corrupted body: skip it, keep the rest of the assembly.
                    methodsUnreadable++;
                    continue;
                }

                if (il is null) continue;
                methodsWithBody++;

                string methodName = md.GetString(method.Name);
                ScanBody(md, typeName, methodName, il, wantedTypes, wantedStrings, wantedInts, byType, stats);
            }
        }

        Console.WriteLine($"methods with readable body : {methodsWithBody}");
        Console.WriteLine($"methods skipped (corrupt)  : {methodsUnreadable}");
        Console.WriteLine($"opcodes decoded            : {stats.Opcodes}");
        Console.WriteLine($"unknown opcode (aborted)   : {stats.UnknownOpcode}");
        Console.WriteLine($"tokens seen / resolved     : {stats.Tokens} / {stats.Resolved}");
        Console.WriteLine();

        foreach ((string typeName, TypeHits hits) in byType
                     .OrderByDescending(pair => pair.Value.Score)
                     .ThenBy(pair => pair.Key, StringComparer.Ordinal)
                     .Take(maxTypes))
        {
            Console.WriteLine($"{typeName}   score {hits.Score}");

            foreach (string detail in hits.Details.Order(StringComparer.Ordinal).Take(12))
            {
                Console.WriteLine($"    {detail}");
            }
        }

        if (byType.Count == 0)
        {
            Console.WriteLine("no matches");
            return 1;
        }

        return 0;
    }

    private static void ScanBody(
        MetadataReader md,
        string typeName,
        string methodName,
        byte[] il,
        List<string> wantedTypes,
        List<string> wantedStrings,
        List<long> wantedInts,
        Dictionary<string, TypeHits> byType,
        ScanStats stats)
    {
        int position = 0;

        while (position >= 0 && position < il.Length)
        {
            ushort code;

            if (il[position] == 0xFE)
            {
                if (position + 1 >= il.Length) return;
                code = (ushort)(0xFE00 | il[position + 1]);
                position += 2;
            }
            else
            {
                code = il[position];
                position += 1;
            }

            stats.Opcodes++;

            if (!Opcodes.TryGetValue(code, out (OperandType Kind, int Size) operand))
            {
                stats.UnknownOpcode++;
                return;
            }

            int operandPosition = position;

            if (operand.Kind == OperandType.InlineSwitch)
            {
                if (position + 4 > il.Length) return;

                int cases = BitConverter.ToInt32(il, position);

                // A corrupted body can claim billions of switch targets; the arithmetic would overflow past the
                // array and the position guard at the top of the loop would then read out of bounds.
                if (cases < 0 || (long)cases * 4 > il.Length - position - 4) return;

                position += 4 + (cases * 4);
                continue;
            }

            if (position + operand.Size > il.Length) return;

            switch (operand.Kind)
            {
                case OperandType.InlineMethod or OperandType.InlineField or OperandType.InlineType
                     or OperandType.InlineTok:
                {
                    int token = BitConverter.ToInt32(il, position);
                    stats.Tokens++;
                    string? name = ResolveToken(md, token);
                    if (name is not null) stats.Resolved++;

                    if (name is not null && MatchesAny(name, wantedTypes))
                    {
                        Record(byType, typeName, $"{methodName}+0x{operandPosition:X4}  {name}");
                    }

                    break;
                }

                case OperandType.InlineString:
                {
                    int token = BitConverter.ToInt32(il, position);

                    if (TryGetUserString(md, token, out string? text) && text is not null)
                    {
                        foreach (string wanted in wantedStrings)
                        {
                            if (text.Contains(wanted, StringComparison.Ordinal))
                            {
                                Record(byType, typeName, $"{methodName}+0x{operandPosition:X4}  str \"{Trim(text)}\"");
                            }
                        }
                    }

                    break;
                }

                case OperandType.InlineI:
                {
                    int value = BitConverter.ToInt32(il, position);

                    if (wantedInts.Contains(value))
                    {
                        Record(byType, typeName, $"{methodName}+0x{operandPosition:X4}  const {value}");
                    }

                    break;
                }

                case OperandType.ShortInlineI:
                {
                    sbyte value = (sbyte)il[position];

                    if (wantedInts.Contains(value))
                    {
                        Record(byType, typeName, $"{methodName}+0x{operandPosition:X4}  const {value}");
                    }

                    break;
                }
            }

            position += operand.Size;
        }
    }

    private static void Record(Dictionary<string, TypeHits> byType, string typeName, string detail)
    {
        if (!byType.TryGetValue(typeName, out TypeHits? hits))
        {
            byType[typeName] = hits = new TypeHits();
        }

        hits.Details.Add(detail);
        hits.Score = hits.Details.Count;
    }

    private static bool MatchesAny(string name, List<string> wanted) =>
        wanted.Any(w => name.Contains(w, StringComparison.Ordinal));

    private static string Trim(string text) =>
        text.Length <= 90 ? text.Replace('\n', ' ') : text[..87].Replace('\n', ' ') + "...";

    private static bool TryGetUserString(MetadataReader md, int token, out string? value)
    {
        value = null;

        try
        {
            Handle handle = MetadataTokens.Handle(token);

            if (handle.Kind != HandleKind.UserString) return false;

            value = md.GetUserString((UserStringHandle)handle);
            return true;
        }
        catch (Exception exception) when (exception is BadImageFormatException or ArgumentException or InvalidCastException)
        {
            return false;
        }
    }

    private static string? ResolveToken(MetadataReader md, int token)
    {
        try
        {
            Handle handle = MetadataTokens.Handle(token);

            return handle.Kind switch
            {
                HandleKind.MemberReference => MemberReferenceName(md, (MemberReferenceHandle)handle),
                HandleKind.MethodDefinition => MethodName(md, (MethodDefinitionHandle)handle),
                HandleKind.FieldDefinition => FieldName(md, (FieldDefinitionHandle)handle),
                HandleKind.TypeReference => TypeReferenceName(md, (TypeReferenceHandle)handle),
                HandleKind.TypeDefinition => FullName(md, (TypeDefinitionHandle)handle),
                HandleKind.TypeSpecification => "<typespec>",
                _ => null,
            };
        }
        catch (Exception exception) when (exception is BadImageFormatException or ArgumentException or InvalidCastException)
        {
            return null;
        }
    }

    private static string MemberReferenceName(MetadataReader md, MemberReferenceHandle handle)
    {
        MemberReference reference = md.GetMemberReference(handle);
        string name = md.GetString(reference.Name);
        string parent = reference.Parent.Kind switch
        {
            HandleKind.TypeReference => TypeReferenceName(md, (TypeReferenceHandle)reference.Parent),
            HandleKind.TypeDefinition => FullName(md, (TypeDefinitionHandle)reference.Parent),
            HandleKind.TypeSpecification => "<typespec>",
            _ => "?",
        };

        return $"{parent}.{name}";
    }

    private static string MethodName(MetadataReader md, MethodDefinitionHandle handle)
    {
        MethodDefinition method = md.GetMethodDefinition(handle);
        return $"{FullName(md, method.GetDeclaringType())}.{md.GetString(method.Name)}";
    }

    private static string FieldName(MetadataReader md, FieldDefinitionHandle handle)
    {
        FieldDefinition field = md.GetFieldDefinition(handle);
        return $"{FullName(md, field.GetDeclaringType())}.{md.GetString(field.Name)}";
    }

    private static string TypeReferenceName(MetadataReader md, TypeReferenceHandle handle)
    {
        try
        {
            TypeReference reference = md.GetTypeReference(handle);
            string name = md.GetString(reference.Name);
            string ns = md.GetString(reference.Namespace);
            return string.IsNullOrEmpty(ns) ? name : $"{ns}.{name}";
        }
        catch (BadImageFormatException)
        {
            return "<bad typeref>";
        }
    }

    private static string FullName(MetadataReader md, TypeDefinitionHandle handle)
    {
        TypeDefinition type = md.GetTypeDefinition(handle);
        string name = md.GetString(type.Name);

        TypeDefinitionHandle declaring = type.GetDeclaringType();

        if (!declaring.IsNil)
        {
            return $"{FullName(md, declaring)}/{name}";
        }

        string ns = md.GetString(type.Namespace);
        return string.IsNullOrEmpty(ns) ? name : $"{ns}.{name}";
    }

    private static Dictionary<ushort, (OperandType Kind, int Size)> BuildOpcodeTable()
    {
        Dictionary<ushort, (OperandType, int)> table = new();

        foreach (FieldInfo field in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
        {
            if (field.FieldType != typeof(OpCode)) continue;

            OpCode opcode = (OpCode)field.GetValue(null)!;
            int size = opcode.OperandType switch
            {
                OperandType.InlineNone => 0,
                OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
                OperandType.InlineVar => 2,
                OperandType.InlineI8 or OperandType.InlineR => 8,
                OperandType.InlineSwitch => 4,
                _ => 4,
            };

            table[(ushort)opcode.Value] = (opcode.OperandType, size);
        }

        return table;
    }

    /// <summary>
    /// Prints every literal field of a type as `value  name`, sorted by value.
    /// </summary>
    /// <remarks>
    /// Added in P383 for the client's `Property` type: it holds 103 `*FieldNumber` constants whose **values**
    /// are the f22 attribute ids (`PowFieldNumber = 1`, `MaxHpFieldNumber = 2`, …). Nothing else in the tool
    /// could read them — `--dump-type` prints method bodies, and the names alone do not carry the numbers.
    /// </remarks>
    private static void DumpConstants(MetadataReader md, string typeFilter)
    {
        int matched = 0;

        foreach (TypeDefinitionHandle typeHandle in md.TypeDefinitions)
        {
            string typeName = FullName(md, typeHandle);

            if (!typeName.Contains(typeFilter, StringComparison.Ordinal)) continue;

            TypeDefinition type = md.GetTypeDefinition(typeHandle);
            List<(string Name, long Value)> rows = [];

            foreach (FieldDefinitionHandle fieldHandle in type.GetFields())
            {
                FieldDefinition field = md.GetFieldDefinition(fieldHandle);
                ConstantHandle constantHandle = field.GetDefaultValue();

                if (constantHandle.IsNil) continue;

                rows.Add((md.GetString(field.Name), ReadConstant(md, md.GetConstant(constantHandle))));
            }

            if (rows.Count == 0) continue;

            matched++;
            Console.WriteLine($"== {typeName}  ({rows.Count} literal field(s))");

            foreach ((string name, long value) in rows.OrderBy(row => row.Value).ThenBy(row => row.Name))
            {
                Console.WriteLine($"   {value,6}  {name}");
            }

            Console.WriteLine();
        }

        if (matched == 0)
        {
            Console.WriteLine($"(no type matching '{typeFilter}' declares literal fields)");
        }
    }

    private static long ReadConstant(MetadataReader md, Constant constant)
    {
        BlobReader reader = md.GetBlobReader(constant.Value);

        return constant.TypeCode switch
        {
            ConstantTypeCode.SByte => reader.ReadSByte(),
            ConstantTypeCode.Byte => reader.ReadByte(),
            ConstantTypeCode.Int16 => reader.ReadInt16(),
            ConstantTypeCode.UInt16 => reader.ReadUInt16(),
            ConstantTypeCode.Int32 => reader.ReadInt32(),
            ConstantTypeCode.UInt32 => reader.ReadUInt32(),
            ConstantTypeCode.Int64 => reader.ReadInt64(),
            ConstantTypeCode.UInt64 => (long)reader.ReadUInt64(),
            _ => 0,
        };
    }

    /// <summary>
    /// Prints the first bytes of every method body of one type, so a packed/encrypted body is obvious: real IL
    /// starts with a small opcode (0x00..0x2A, 0x72 for ldstr, 0x28 for call) and follows a readable pattern,
    /// while an encrypted body looks like noise.
    /// </summary>
    private static void DumpType(PEReader pe, MetadataReader md, string typeFilter)
    {
        int bodies = 0;
        int noise = 0;

        foreach (TypeDefinitionHandle typeHandle in md.TypeDefinitions)
        {
            string typeName = FullName(md, typeHandle);

            if (!typeName.Contains(typeFilter, StringComparison.Ordinal)) continue;

            Console.WriteLine($"== {typeName}");

            TypeDefinition type = md.GetTypeDefinition(typeHandle);

            foreach (MethodDefinitionHandle methodHandle in type.GetMethods())
            {
                MethodDefinition method = md.GetMethodDefinition(methodHandle);

                if (method.RelativeVirtualAddress == 0) continue;

                byte[]? il;

                try
                {
                    il = pe.GetMethodBody(method.RelativeVirtualAddress).GetILBytes();
                }
                catch (Exception)
                {
                    Console.WriteLine($"   {md.GetString(method.Name),-40} <body unreadable>");
                    continue;
                }

                if (il is null || il.Length == 0) continue;

                bodies++;

                bool looksLikeIl = il[0] <= 0x2B || il[0] is 0x28 or 0x72 or 0x6F or 0x14 or 0x16;
                if (!looksLikeIl) noise++;

                Console.WriteLine($"   {md.GetString(method.Name),-40} len {il.Length,5}  {Convert.ToHexString(il[..Math.Min(12, il.Length)])}");
            }
        }

        Console.WriteLine();
        Console.WriteLine($"bodies {bodies}, bodies whose first byte is not a plausible opcode: {noise}");
    }

    /// <summary>
    /// Finds the single-byte XOR key the client masks its method bodies with.
    /// </summary>
    /// <remarks>
    /// Method bodies in `Assembly-CSharp.dll` are not IL on disk: every one starts with a byte in 0x31-0x3A, and
    /// `0x33 ^ 0x31 = 0x02` (ldarg.0), `0x37 ^ 0x31 = 0x06` (ldloc.0), `0x3A ^ 0x31 = 0x0B` (stloc.1) — the
    /// canonical openings of a constructor and a normal method. This scores all 256 keys by how many bodies
    /// decrypt into an opcode stream that decodes exactly to the body's length, which is the signature of a
    /// correct key: a wrong key desynchronises within a few instructions.
    /// </remarks>
    private static void XorProbe(PEReader pe, MetadataReader md)
    {
        List<byte[]> bodies = [];

        foreach (TypeDefinitionHandle typeHandle in md.TypeDefinitions)
        {
            TypeDefinition type = md.GetTypeDefinition(typeHandle);

            foreach (MethodDefinitionHandle methodHandle in type.GetMethods())
            {
                MethodDefinition method = md.GetMethodDefinition(methodHandle);
                if (method.RelativeVirtualAddress == 0) continue;

                try
                {
                    byte[]? il = pe.GetMethodBody(method.RelativeVirtualAddress).GetILBytes();
                    if (il is { Length: > 0 }) bodies.Add(il);
                }
                catch (Exception)
                {
                    // unreadable body: not part of the sample either way
                }

                if (bodies.Count >= 4000) break;
            }

            if (bodies.Count >= 4000) break;
        }

        Console.WriteLine($"sampled bodies: {bodies.Count}");
        Console.WriteLine();

        List<(int Key, int Clean, int Total)> scores = [];

        for (int key = 0; key < 256; key++)
        {
            int clean = 0;

            foreach (byte[] body in bodies)
            {
                if (KeyFits(body, (byte)key)) clean++;
            }

            if (clean > bodies.Count / 4) scores.Add((key, clean, bodies.Count));
        }

        foreach ((int key, int clean, int total) in scores.OrderByDescending(s => s.Clean).Take(6))
        {
            Console.WriteLine($"key 0x{key:X2}: {clean}/{total} bodies decode exactly ({clean * 100.0 / total:F1}%)");
        }
    }

    /// <summary>True when XOR-ing the body with the key yields an opcode stream that ends exactly at its length.</summary>
    private static bool KeyFits(byte[] body, byte key)
    {
        byte[] plain = new byte[body.Length];

        for (int i = 0; i < body.Length; i++) plain[i] = (byte)(body[i] ^ key);

        int position = 0;

        while (position < plain.Length)
        {
            ushort code;

            if (plain[position] == 0xFE)
            {
                if (position + 1 >= plain.Length) return false;
                code = (ushort)(0xFE00 | plain[position + 1]);
                position += 2;
            }
            else
            {
                code = plain[position];
                position += 1;
            }

            if (!Opcodes.TryGetValue(code, out (OperandType Kind, int Size) operand)) return false;

            if (operand.Kind == OperandType.InlineSwitch)
            {
                if (position + 4 > plain.Length) return false;
                int cases = BitConverter.ToInt32(plain, position);
                if (cases < 0 || (long)cases * 4 > plain.Length - position - 4) return false;
                position += 4 + (cases * 4);
                continue;
            }

            if (position + operand.Size > plain.Length) return false;
            position += operand.Size;
        }

        return true;
    }

    /// <summary>
    /// Finds types whose *signatures* mention a given type: fields, method parameters and return values, base
    /// types, properties and events.
    /// </summary>
    /// <remarks>
    /// Method bodies in this client are protected (see <see cref="XorProbe"/>), so IL cannot be searched offline —
    /// but signatures are plain metadata and survive intact. A class that drives the Neural Helix necessarily
    /// holds or passes `SquadTalentGroupData` / `SquadTalentGunData` / `Gun`, which is enough to find it without
    /// ever reading a body.
    /// </remarks>
    private static void ScanSignatures(MetadataReader md, List<string> wanted)
    {
        NameProvider provider = new(md);
        Dictionary<string, List<string>> hits = new(StringComparer.Ordinal);

        foreach (TypeDefinitionHandle typeHandle in md.TypeDefinitions)
        {
            TypeDefinition type = md.GetTypeDefinition(typeHandle);
            string typeName = FullName(md, typeHandle);

            void Note(string where, string signature)
            {
                if (!wanted.Any(w => signature.Contains(w, StringComparison.Ordinal))) return;

                if (!hits.TryGetValue(typeName, out List<string>? list)) hits[typeName] = list = [];
                list.Add($"{where}: {signature}");
            }

            if (!type.BaseType.IsNil) Note("base", ResolveToken(md, MetadataTokens.GetToken(type.BaseType)) ?? "?");

            foreach (FieldDefinitionHandle fieldHandle in type.GetFields())
            {
                try
                {
                    FieldDefinition field = md.GetFieldDefinition(fieldHandle);
                    Note($"field {md.GetString(field.Name)}", field.DecodeSignature(provider, null));
                }
                catch (Exception)
                {
                    // signature unreadable: skip
                }
            }

            foreach (MethodDefinitionHandle methodHandle in type.GetMethods())
            {
                try
                {
                    MethodDefinition method = md.GetMethodDefinition(methodHandle);
                    MethodSignature<string> signature = method.DecodeSignature(provider, null);
                    Note($"method {md.GetString(method.Name)}({string.Join(", ", signature.ParameterTypes)})",
                        $"{signature.ReturnType}({string.Join(", ", signature.ParameterTypes)})");
                }
                catch (Exception)
                {
                    // signature unreadable: skip
                }
            }

            foreach (PropertyDefinitionHandle propertyHandle in type.GetProperties())
            {
                try
                {
                    PropertyDefinition property = md.GetPropertyDefinition(propertyHandle);
                    Note($"property {md.GetString(property.Name)}", property.DecodeSignature(provider, null).ReturnType);
                }
                catch (Exception)
                {
                    // signature unreadable: skip
                }
            }
        }

        foreach ((string typeName, List<string> list) in hits.OrderByDescending(h => h.Value.Count).ThenBy(h => h.Key, StringComparer.Ordinal))
        {
            Console.WriteLine($"{typeName}   {list.Count} signature hit(s)");
            foreach (string line in list.Distinct().Take(6)) Console.WriteLine($"    {line}");
        }

        Console.WriteLine();
        Console.WriteLine($"{hits.Count} type(s) matched");
    }

    /// <summary>Resolves signature blobs to readable type names.</summary>
    private sealed class NameProvider(MetadataReader md) : ISignatureTypeProvider<string, object?>
    {
        public string GetArrayType(string elementType, ArrayShape shape) => $"{elementType}[,]";
        public string GetByReferenceType(string elementType) => $"{elementType}&";
        public string GetFunctionPointerType(MethodSignature<string> signature) => "fnptr";
        public string GetGenericInstantiation(string genericType, ImmutableArray<string> typeArguments) => $"{genericType}<{string.Join(",", typeArguments)}>";
        public string GetGenericMethodParameter(object? genericContext, int index) => $"!!{index}";
        public string GetGenericTypeParameter(object? genericContext, int index) => $"!{index}";
        public string GetModifiedType(string modifier, string unmodifiedType, bool isRequired) => unmodifiedType;
        public string GetPinnedType(string elementType) => elementType;
        public string GetPointerType(string elementType) => $"{elementType}*";
        public string GetPrimitiveType(PrimitiveTypeCode typeCode) => typeCode.ToString();
        public string GetSZArrayType(string elementType) => $"{elementType}[]";
        public string GetTypeFromDefinition(MetadataReader reader, TypeDefinitionHandle handle, byte rawTypeKind) => FullName(reader, handle);
        public string GetTypeFromReference(MetadataReader reader, TypeReferenceHandle handle, byte rawTypeKind) => TypeReferenceName(reader, handle);
        public string GetTypeFromSpecification(MetadataReader reader, object? genericContext, TypeSpecificationHandle handle, byte rawTypeKind)
        {
            // Generic instantiations carry their element types here; returning a placeholder would hide
            // List<SquadTalentGroupData>-shaped fields, which is exactly the shape the Helix UI holds.
            try
            {
                return reader.GetTypeSpecification(handle).DecodeSignature(this, genericContext);
            }
            catch (Exception exception) when (exception is BadImageFormatException or ArgumentException or InvalidCastException)
            {
                return "<spec>";
            }
        }
    }

    private static void PrintUsage()
    {
        Console.Error.WriteLine("""
            ClientInspect — find which client types use a member, string or constant.

              --assembly <path>   managed assembly to scan (e.g. Assembly-CSharp.dll.bytes)
              --uses <name>       type or member name to look for (repeatable, substring match)
              --string <text>     user string to look for (repeatable, substring match)
              --int <number>      integer constant to look for (repeatable)
              --max <n>           how many candidate types to print (default 40)
              --dump-type <name>  print the raw bytes of every method body of one type
              --xor-probe         find the single-byte XOR key the client masks method bodies with
              --sig <name>        find types whose fields/methods/properties mention a type (works on packed bodies)
              --consts <name>     print every literal field of a matching type as `value  name`
            """);
    }

    private sealed class ScanStats
    {
        public int Opcodes;
        public int UnknownOpcode;
        public int Tokens;
        public int Resolved;
    }

    private sealed class TypeHits
    {
        public SortedSet<string> Details { get; } = new(StringComparer.Ordinal);

        public int Score { get; set; }
    }
}
