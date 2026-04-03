using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace LinqToStdf.SourceGen.Generator
{
    [Generator(LanguageNames.CSharp)]
    public sealed class StdfRecordConverterGenerator : IIncrementalGenerator
    {
        private const string FieldLayoutAttr           = "LinqToStdf.Attributes.FieldLayoutAttribute";
        private const string StringFieldLayoutAttr     = "LinqToStdf.Attributes.StringFieldLayoutAttribute";
        private const string TimeFieldLayoutAttr       = "LinqToStdf.Attributes.TimeFieldLayoutAttribute";
        private const string ArrayFieldLayoutAttr      = "LinqToStdf.Attributes.ArrayFieldLayoutAttribute";
        private const string NibbleArrayFieldLayoutAttr = "LinqToStdf.Attributes.NibbleArrayFieldLayoutAttribute";
        private const string FlaggedFieldLayoutAttr    = "LinqToStdf.Attributes.FlaggedFieldLayoutAttribute";
        private const string FlaggedArrayFieldLayoutAttr = "LinqToStdf.Attributes.FlaggedArrayFieldLayoutAttribute";
        private const string DependencyPropertyAttr    = "LinqToStdf.Attributes.DependencyProperty";
        private const string StdfRecordBase            = "LinqToStdf.StdfRecord";

        /// <summary>
        /// Called once by Roslyn. We register a syntax provider that filters
        /// for class declarations and then transforms them into record
        /// metadata, which finally drives source emission.
        /// </summary>
        public void Initialize(IncrementalGeneratorInitializationContext context)
        {
            // ---------------------------------------------------------------
            // STEP 1 -- Collect candidate class declarations.
            //           We look for any class that has at least one attribute
            //           whose name starts with one of our known layout names.
            //           This is a cheap syntactic filter; semantic validation
            //           happens in the transform step.
            // ---------------------------------------------------------------
            var recordClasses = context.SyntaxProvider
                .CreateSyntaxProvider(
                    predicate: static (node, _) => IsCandidateClass(node),
                    transform: static (ctx, _) => GetRecordInfo(ctx))
                .Where(static info => info is not null)
                .Collect();

            // ---------------------------------------------------------------
            // STEP 2 -- Generate source from the collected record metadata.
            context.RegisterSourceOutput(recordClasses, static (spc, records) =>
            {
                var validRecords = records
                    .Where(r => r is not null)
                    .Cast<RecordInfo>()
                    .ToList();

                if (validRecords.Count == 0) return;

                foreach (var rec in validRecords)
                {
                    var hasRealFields = rec.Fields.Any(f => f.Kind != FieldKind.Dependency);
                    if (!hasRealFields) continue;

                    var perRecordSource = GeneratePerRecordSource(rec);
                    spc.AddSource($"{rec.ClassName}.g.cs", perRecordSource);
                }

                var regSource = GenerateRegistrationSource(validRecords);
                spc.AddSource("GeneratedRegistration.g.cs", regSource);
            });
        }

        private static bool IsCandidateClass(SyntaxNode node)
        {
            return node is ClassDeclarationSyntax cds
                && cds.AttributeLists.Count > 0;
        }

        private static RecordInfo? GetRecordInfo(GeneratorSyntaxContext ctx)
        {
            var classDecl = (ClassDeclarationSyntax)ctx.Node;
            var model = ctx.SemanticModel;
            var symbol = model.GetDeclaredSymbol(classDecl);
            if (symbol is null) return null;

            if (!InheritsFrom(symbol, StdfRecordBase)) return null;
            if (symbol.IsAbstract) return null;

            var fields = new List<FieldInfo>();
            for (INamedTypeSymbol? current = symbol;
                 current is not null && current.ToDisplayString() != StdfRecordBase;
                 current = current.BaseType)
            {
                foreach (var attr in current.GetAttributes())
                {
                    var attrClass = attr.AttributeClass;
                    if (attrClass is null) continue;
                    var attrFqn = attrClass.ToDisplayString();

                    if (!IsFieldLayoutAttribute(attrFqn)) continue;

                    var fi = ParseFieldInfo(attr, attrFqn);
                    if (fi is not null)
                        fields.Add(fi);
                }
            }

            if (fields.Count == 0) return null;

            fields.Sort((a, b) => a.FieldIndex.CompareTo(b.FieldIndex));

            var fullName = symbol.ToDisplayString();
            var ns = symbol.ContainingNamespace?.ToDisplayString() ?? "";

            return new RecordInfo(
                FullName: fullName,
                Namespace: ns,
                ClassName: symbol.Name,
                Fields: fields);
        }

        private static bool InheritsFrom(INamedTypeSymbol symbol, string baseFqn)
        {
            var current = symbol.BaseType;
            while (current is not null)
            {
                if (current.ToDisplayString() == baseFqn) return true;
                current = current.BaseType;
            }
            return false;
        }

        private static bool IsFieldLayoutAttribute(string fqn)
        {
            return fqn == FieldLayoutAttr
                || fqn == StringFieldLayoutAttr
                || fqn == TimeFieldLayoutAttr
                || fqn == ArrayFieldLayoutAttr
                || fqn == NibbleArrayFieldLayoutAttr
                || fqn == FlaggedFieldLayoutAttr
                || fqn == FlaggedArrayFieldLayoutAttr
                || fqn == DependencyPropertyAttr;
        }

        private static FieldInfo? ParseFieldInfo(AttributeData attr, string attrFqn)
        {
            var namedArgs = new Dictionary<string, TypedConstant>();
            foreach (var kvp in attr.NamedArguments)
                namedArgs[kvp.Key] = kvp.Value;

            if (!namedArgs.TryGetValue("FieldIndex", out var fieldIndexConst))
                return null;
            int fieldIndex = (int)fieldIndexConst.Value!;

            var kind = FieldKind.Normal;
            if (attrFqn == DependencyPropertyAttr)         kind = FieldKind.Dependency;
            else if (attrFqn == TimeFieldLayoutAttr)       kind = FieldKind.Time;
            else if (attrFqn == StringFieldLayoutAttr)     kind = FieldKind.String;
            else if (attrFqn == NibbleArrayFieldLayoutAttr) kind = FieldKind.NibbleArray;
            else if (attrFqn == FlaggedArrayFieldLayoutAttr) kind = FieldKind.FlaggedArray;
            else if (attrFqn == ArrayFieldLayoutAttr)      kind = FieldKind.Array;
            else if (attrFqn == FlaggedFieldLayoutAttr)    kind = FieldKind.Flagged;

            string? fieldTypeName = null;
            if (kind == FieldKind.Time)
            {
                fieldTypeName = "System.DateTime";
            }
            else if (kind == FieldKind.String)
            {
                fieldTypeName = "string";
            }
            else if (kind == FieldKind.NibbleArray)
            {
                fieldTypeName = "byte";
            }
            else if (namedArgs.TryGetValue("FieldType", out var ftConst) && ftConst.Value is INamedTypeSymbol fts)
            {
                fieldTypeName = fts.ToDisplayString();
            }

            string? recordProperty = null;
            if (namedArgs.TryGetValue("RecordProperty", out var rpConst))
                recordProperty = rpConst.Value as string;

            object? missingValue = null;
            bool hasMissingValue = false;
            if (namedArgs.TryGetValue("MissingValue", out var mvConst))
            {
                missingValue = mvConst.Value;
                hasMissingValue = true;
            }
            if (!hasMissingValue && kind == FieldKind.String)
            {
                missingValue = "";
                hasMissingValue = true;
            }
            if (!hasMissingValue && kind == FieldKind.Time)
            {
                missingValue = "__EPOCH__";
                hasMissingValue = true;
            }

            bool persistMissingValue = false;
            if (namedArgs.TryGetValue("PersistMissingValue", out var pmvConst))
                persistMissingValue = (bool)pmvConst.Value!;
            if (kind == FieldKind.Flagged || kind == FieldKind.FlaggedArray)
                persistMissingValue = true;

            bool isOptional = false;
            if (namedArgs.TryGetValue("IsOptional", out var optConst))
                isOptional = (bool)optConst.Value!;
            if (kind == FieldKind.Array || kind == FieldKind.NibbleArray
                || kind == FieldKind.Flagged || kind == FieldKind.FlaggedArray)
                isOptional = true;

            int stringLength = -1;
            if (namedArgs.TryGetValue("Length", out var slConst) && slConst.Value is int slVal)
                stringLength = slVal;

            int arrayLengthFieldIndex = -1;
            if (namedArgs.TryGetValue("ArrayLengthFieldIndex", out var alConst))
                arrayLengthFieldIndex = (int)alConst.Value!;

            int flagIndex = -1;
            byte flagMask = 0;
            if (namedArgs.TryGetValue("FlagIndex", out var fiConst))
                flagIndex = (int)fiConst.Value!;
            if (namedArgs.TryGetValue("FlagMask", out var fmConst))
                flagMask = (byte)fmConst.Value!;

            int dependentOnIndex = -1;
            if (namedArgs.TryGetValue("DependentOnIndex", out var doConst))
                dependentOnIndex = (int)doConst.Value!;

            return new FieldInfo(
                FieldIndex: fieldIndex,
                Kind: kind,
                FieldTypeName: fieldTypeName,
                RecordProperty: recordProperty,
                MissingValue: missingValue,
                HasMissingValue: hasMissingValue,
                PersistMissingValue: persistMissingValue,
                IsOptional: isOptional,
                StringLength: stringLength,
                ArrayLengthFieldIndex: arrayLengthFieldIndex,
                FlagIndex: flagIndex,
                FlagMask: flagMask,
                DependentOnIndex: dependentOnIndex);
        }

        private static string GeneratePerRecordSource(RecordInfo rec)
        {
            var sb = new StringBuilder();

            sb.AppendLine("// <auto-generated/>");
            sb.AppendLine($"// Source-generated converter and unconverter for {rec.ClassName}.");
            sb.AppendLine("// Use F12 on the class name to navigate to the hand-written partial definition.");
            sb.AppendLine("// DO NOT EDIT THIS FILE MANUALLY -- it will be overwritten on every build.");
            sb.AppendLine();
            sb.AppendLine("#nullable enable");
            sb.AppendLine();
            sb.AppendLine("using System;");
            sb.AppendLine("using System.Collections;");
            sb.AppendLine("using System.IO;");
            sb.AppendLine("using LinqToStdf;");
            sb.AppendLine("using Microsoft.Extensions.Logging;");
            sb.AppendLine();
            sb.AppendLine($"namespace {rec.Namespace}");
            sb.AppendLine("{");
            sb.AppendLine($"    /// <summary>");
            sb.AppendLine($"    /// Source-generated partial containing the binary converter and");
            sb.AppendLine($"    /// unconverter for <see cref=\"{rec.ClassName}\"/>.");
            sb.AppendLine($"    /// </summary>");
            sb.AppendLine($"    public partial class {rec.ClassName}");
            sb.AppendLine($"    {{");

            // Converter method
            GenerateConverterMethod(sb, rec);
            sb.AppendLine();

            // Unconverter method
            GenerateUnconverterMethod(sb, rec);

            sb.AppendLine($"    }}"); // end partial class
            sb.AppendLine("}"); // end namespace

            return sb.ToString();
        }

        private static string GenerateRegistrationSource(List<RecordInfo> records)
        {
            var sb = new StringBuilder();

            sb.AppendLine("// <auto-generated/>");
            sb.AppendLine("// Registration helper that wires all source-generated converters.");
            sb.AppendLine("// DO NOT EDIT THIS FILE MANUALLY -- it will be overwritten on every build.");
            sb.AppendLine();
            sb.AppendLine("#nullable enable");
            sb.AppendLine();
            sb.AppendLine("using System;");
            sb.AppendLine("using System.Collections.Generic;");
            sb.AppendLine("using LinqToStdf;");
            sb.AppendLine("using LinqToStdf.Records.V4;");
            sb.AppendLine("using Microsoft.Extensions.Logging;");
            sb.AppendLine();

            sb.AppendLine("namespace LinqToStdf.SourceGenConverters");
            sb.AppendLine("{");
            sb.AppendLine("    /// <summary>");
            sb.AppendLine("    /// Provides a single registration entry point that wires all source-generated");
            sb.AppendLine("    /// converters and unconverters into a <see cref=\"RecordConverterFactory\"/>.");
            sb.AppendLine("    /// Each record's Convert/Unconvert methods live on the record class itself");
            sb.AppendLine("    /// as static methods in a partial class file ({ClassName}.g.cs).");
            sb.AppendLine("    /// </summary>");
            sb.AppendLine("    public static class GeneratedRegistration");
            sb.AppendLine("    {");
            sb.AppendLine("        /// <summary>");
            sb.AppendLine("        /// Registers every source-generated converter and unconverter");
            sb.AppendLine("        /// for the discovered StdfRecord subclasses.");
            sb.AppendLine("        /// </summary>");
            sb.AppendLine("        public static void RegisterAll(RecordConverterFactory factory, ILogger? logger = null, ICollection<RecordType>? excludedTypes = null)");
            sb.AppendLine("        {");
            sb.AppendLine("            if (factory == null) throw new ArgumentNullException(nameof(factory));");
            sb.AppendLine();

            foreach (var rec in records)
            {
                var hasRealFields = rec.Fields.Any(f => f.Kind != FieldKind.Dependency);
                if (!hasRealFields) continue;

                sb.AppendLine($"            // {rec.ClassName}");
                sb.AppendLine($"            {{");
                sb.AppendLine($"                var rt = new {rec.FullName}().RecordType;");
                sb.AppendLine($"                if (excludedTypes == null || !excludedTypes.Contains(rt))");
                sb.AppendLine($"                {{");
                sb.AppendLine($"                    factory.RegisterRecordConverter(rt, {rec.FullName}.Convert);");
                sb.AppendLine($"                    factory.RegisterRecordUnconverter(typeof({rec.FullName}), {rec.FullName}.Unconvert);");
                sb.AppendLine($"                }}");
                sb.AppendLine($"            }}");
                sb.AppendLine();
            }

            sb.AppendLine("        }");
            sb.AppendLine("    }"); // end GeneratedRegistration
            sb.AppendLine("}"); // end namespace

            return sb.ToString();
        }

        private static void GenerateConverterMethod(StringBuilder sb, RecordInfo rec)
        {
            sb.AppendLine($"        // -----------------------------------------------------------------");
            sb.AppendLine($"        // Converter for {rec.FullName}");
            sb.AppendLine($"        // Reads binary content from an UnknownRecord and populates the");
            sb.AppendLine($"        // strongly-typed record properties.");
            sb.AppendLine($"        // -----------------------------------------------------------------");
            sb.AppendLine($"        public static StdfRecord Convert(UnknownRecord ur)");
            sb.AppendLine($"        {{");

            // Step 1: Create the concrete record instance
            sb.AppendLine($"            // Create the target record instance");
            sb.AppendLine($"            var record = new {rec.FullName}();");
            sb.AppendLine();

            // Logging: emit Trace-level call at entry (zero-alloc when Logger is null or Trace disabled)
            sb.AppendLine($"            // Log record conversion (zero-alloc when Logger is null or Trace disabled)");
            sb.AppendLine($"            if (Logger is {{}} logger) StdfLog.ConvertingRecord(logger, \"{rec.ClassName}\", ur.Content.Length);");
            sb.AppendLine();

            // Step 2: Validate record type compatibility
            sb.AppendLine($"            // Validate that the UnknownRecord's type matches the target");
            sb.AppendLine($"            ur.EnsureConvertibleTo(record);");
            sb.AppendLine();

            // Step 3: Open a binary reader over the record's raw content
            sb.AppendLine($"            // Open a BinaryReader over the raw record bytes");
            sb.AppendLine($"            using (var reader = ur.GetBinaryReaderForContent())");
            sb.AppendLine($"            {{");

            // Step 4: Read each field in order, skipping DependencyProperty entries
            foreach (var field in rec.Fields)
            {
                if (field.Kind == FieldKind.Dependency) continue;

                GenerateFieldRead(sb, rec, field);
            }

            sb.AppendLine($"            }}"); // end using reader
            sb.AppendLine();

            // Step 5: Return the populated record
            sb.AppendLine($"            // Log successful conversion");
            sb.AppendLine($"            if (Logger is {{}} logger2) StdfLog.RecordConverted(logger2, \"{rec.ClassName}\");");
            sb.AppendLine();
            sb.AppendLine($"            // Return the fully-populated record");
            sb.AppendLine($"            return record;");
            sb.AppendLine($"        }}");
        }

        private static void GenerateFieldRead(StringBuilder sb, RecordInfo rec, FieldInfo field)
        {
            sb.AppendLine();
            sb.AppendLine($"                // --- Field {field.FieldIndex}: {field.RecordProperty ?? "(no property)"} ---");

            // End-of-stream guard: if the reader is exhausted, stop parsing
            // (STDF allows optional trailing fields to be omitted)
            sb.AppendLine($"                // Guard: stop if we've reached the end of the record content");
            sb.AppendLine($"                if (reader.AtEndOfStream) return record;");

            string fieldTypeName = field.FieldTypeName ?? "byte";
            string localVar = $"field{field.FieldIndex}";

            // ---- ARRAY fields ----
            if (field.Kind == FieldKind.Array || field.Kind == FieldKind.NibbleArray
                || field.Kind == FieldKind.FlaggedArray)
            {
                GenerateArrayFieldRead(sb, rec, field);
                return;
            }

            // ---- SCALAR / STRING fields ----
            string csharpType = MapToCSharpType(fieldTypeName);

            if (field.Kind == FieldKind.String && field.StringLength > 0)
            {
                // Fixed-length string: pass the length to ReadString
                sb.AppendLine($"                // Read fixed-length string ({field.StringLength} chars)");
                sb.AppendLine($"                {csharpType} {localVar} = reader.ReadString({field.StringLength});");
            }
            else
            {
                string readMethod = GetReadMethodName(fieldTypeName);
                sb.AppendLine($"                // Read {csharpType} value");
                sb.AppendLine($"                {csharpType} {localVar} = reader.{readMethod}();");
            }

            if (field.RecordProperty is null)
            {
                sb.AppendLine($"                // No property to assign -- value kept as local for later fields");
                return;
            }

            if (field.Kind == FieldKind.Flagged && field.FlagIndex >= 0)
            {
                sb.AppendLine($"                // Flagged field: skip assignment if flag bit is set");
                sb.AppendLine($"                if ((field{field.FlagIndex} & 0x{field.FlagMask:X2}) == 0)");
                sb.AppendLine($"                {{");
                GeneratePropertyAssignment(sb, rec, field, localVar, "    ");
                sb.AppendLine($"                }}");
                return;
            }

            if (field.HasMissingValue && !field.PersistMissingValue && field.MissingValue is not null)
            {
                string missingLiteral = FormatLiteral(field.MissingValue, fieldTypeName);
                sb.AppendLine($"                // Skip assignment if value equals the 'missing' sentinel");
                sb.AppendLine($"                if (!{localVar}.Equals({missingLiteral}))");
                sb.AppendLine($"                {{");
                GeneratePropertyAssignment(sb, rec, field, localVar, "    ");
                sb.AppendLine($"                }}");
                return;
            }

            GeneratePropertyAssignment(sb, rec, field, localVar, "");
        }

        private static void GenerateArrayFieldRead(StringBuilder sb, RecordInfo rec, FieldInfo field)
        {
            string fieldTypeName = field.FieldTypeName ?? "byte";
            string csharpElementType = MapToCSharpType(fieldTypeName);
            string localVar = $"field{field.FieldIndex}";
            string lengthLocal = $"field{field.ArrayLengthFieldIndex}";

            sb.AppendLine($"                if ({lengthLocal} != 0)");
            sb.AppendLine($"                {{");

            if (field.Kind == FieldKind.NibbleArray)
            {
                sb.AppendLine($"                    // Read nibble array (each nibble -> one byte)");
                sb.AppendLine($"                    {csharpElementType}[] {localVar} = reader.ReadNibbleArray({lengthLocal});");
            }
            else
            {
                string readMethod = GetArrayReadMethodName(fieldTypeName);
                sb.AppendLine($"                    // Read {csharpElementType}[] array");
                sb.AppendLine($"                    {csharpElementType}[] {localVar} = reader.{readMethod}({lengthLocal});");
            }

            if (field.RecordProperty is not null)
            {
                if (field.Kind == FieldKind.FlaggedArray && field.FlagIndex >= 0)
                {
                    sb.AppendLine($"                    // Flagged array: only assign if flag bit is clear");
                    sb.AppendLine($"                    if ((field{field.FlagIndex} & 0x{field.FlagMask:X2}) == 0)");
                    sb.AppendLine($"                        record.{field.RecordProperty} = {localVar};");
                }
                else
                {
                    sb.AppendLine($"                    record.{field.RecordProperty} = {localVar};");
                }
            }

            sb.AppendLine($"                }}");
            sb.AppendLine($"                else");
            sb.AppendLine($"                {{");
            sb.AppendLine($"                    // Length is zero -- skip the array entirely");
            sb.AppendLine($"                }}");
        }

        private static void GeneratePropertyAssignment(
            StringBuilder sb, RecordInfo rec, FieldInfo field, string localVar, string extraIndent)
        {
            sb.AppendLine($"                {extraIndent}record.{field.RecordProperty} = {localVar};");
        }

        private static void GenerateUnconverterMethod(StringBuilder sb, RecordInfo rec)
        {
            sb.AppendLine($"        // -----------------------------------------------------------------");
            sb.AppendLine($"        // Unconverter for {rec.FullName}");
            sb.AppendLine($"        // Reads property values from the typed record and writes binary");
            sb.AppendLine($"        // content to produce an UnknownRecord.");
            sb.AppendLine($"        // -----------------------------------------------------------------");
            sb.AppendLine($"        public static UnknownRecord Unconvert(StdfRecord rec, Endian endian)");
            sb.AppendLine($"        {{");

            // Step 1: Cast to the concrete type
            sb.AppendLine($"            // Cast the abstract record to its concrete type");
            sb.AppendLine($"            var record = ({rec.FullName})rec;");
            sb.AppendLine();

            // Logging: emit Trace-level call at entry
            sb.AppendLine($"            // Log record unconversion (zero-alloc when Logger is null or Trace disabled)");
            sb.AppendLine($"            if (Logger is {{}} logger) StdfLog.UnconvertingRecord(logger, \"{rec.ClassName}\");");
            sb.AppendLine();

            // Step 2: Track whether we've started writing
            // (fields are written from last to first, then reversed)
            sb.AppendLine($"            // Flag: have we started writing any field yet?");
            sb.AppendLine($"            // The unconverter writes fields from LAST to FIRST so that");
            sb.AppendLine($"            // trailing optional/missing fields can be omitted.");
            sb.AppendLine($"            bool startedWriting = false;");
            sb.AppendLine();

            // Step 3: Open a MemoryStream + BinaryWriter for backwards writing
            sb.AppendLine($"            // Write into a MemoryStream. BinaryWriter is created with");
            sb.AppendLine($"            // writeBackwards=true so fields are written in reverse order");
            sb.AppendLine($"            // and then the whole byte array is reversed at the end.");
            sb.AppendLine($"            using var ms = new MemoryStream();");
            sb.AppendLine($"            var writer = new LinqToStdf.BinaryWriter(ms, endian, writeBackwards: true);");
            sb.AppendLine();

            // Step 4: Write fields in reverse order (skip DependencyProperty)
            var realFields = rec.Fields
                .Where(f => f.Kind != FieldKind.Dependency)
                .ToList();

            // We need to handle flag byte initialization for unconverting
            // Collect which field indices are flag bytes used by flagged fields
            var flagFieldIndices = new HashSet<int>();
            foreach (var f in realFields)
            {
                if ((f.Kind == FieldKind.Flagged || f.Kind == FieldKind.FlaggedArray) && f.FlagIndex >= 0)
                    flagFieldIndices.Add(f.FlagIndex);
            }

            // Declare flag byte locals if needed
            foreach (var flagIdx in flagFieldIndices.OrderBy(x => x))
            {
                sb.AppendLine($"            // Local for flag byte at field index {flagIdx}");
                sb.AppendLine($"            byte flagByte{flagIdx} = 0;");
            }
            if (flagFieldIndices.Count > 0) sb.AppendLine();

            // Write fields in REVERSE order
            for (int i = realFields.Count - 1; i >= 0; i--)
            {
                var field = realFields[i];
                GenerateFieldWrite(sb, rec, field, flagFieldIndices);
            }

            sb.AppendLine();

            // Step 5: Get the content bytes and reverse them
            sb.AppendLine($"            // Retrieve the accumulated bytes and reverse them");
            sb.AppendLine($"            // (because they were written backwards for truncation purposes)");
            sb.AppendLine($"            byte[] content = ms.ToArray();");
            sb.AppendLine($"            Array.Reverse(content);");
            sb.AppendLine();

            // Step 6: Create and return the UnknownRecord
            sb.AppendLine($"            // Log successful unconversion");
            sb.AppendLine($"            if (Logger is {{}} logger2) StdfLog.RecordUnconverted(logger2, \"{rec.ClassName}\", content.Length);");
            sb.AppendLine();
            sb.AppendLine($"            // Build the final UnknownRecord from the binary content");
            sb.AppendLine($"            return new UnknownRecord(record.RecordType, content, endian);");
            sb.AppendLine($"        }}");
        }

        private static void GenerateFieldWrite(
            StringBuilder sb, RecordInfo rec, FieldInfo field, HashSet<int> flagFieldIndices)
        {
            sb.AppendLine();
            sb.AppendLine($"            // --- Write field {field.FieldIndex}: {field.RecordProperty ?? "(no property)"} ---");

            string fieldTypeName = field.FieldTypeName ?? "byte";
            string csharpType = MapToCSharpType(fieldTypeName);

            if (field.Kind == FieldKind.Array || field.Kind == FieldKind.NibbleArray
                || field.Kind == FieldKind.FlaggedArray)
            {
                GenerateArrayFieldWrite(sb, rec, field);
                return;
            }

            if (field.RecordProperty is not null)
            {
                bool isValueType = IsValueType(fieldTypeName);

                if (isValueType)
                {
                    sb.AppendLine($"            // Check if the nullable property has a value");
                    sb.AppendLine($"            if (record.{field.RecordProperty} is {csharpType} val{field.FieldIndex})");
                    sb.AppendLine($"            {{");

                    sb.AppendLine($"                startedWriting = true;");
                    if (flagFieldIndices.Contains(field.FieldIndex))
                    {
                        GenerateWriteCall(sb, field, $"(byte)(val{field.FieldIndex} | flagByte{field.FieldIndex})", "    ");
                    }
                    else
                    {
                        GenerateWriteCall(sb, field, $"val{field.FieldIndex}", "    ");
                    }

                    sb.AppendLine($"            }}");
                    sb.AppendLine($"            else");
                    sb.AppendLine($"            {{");

                    if (field.Kind == FieldKind.Flagged && field.FlagIndex >= 0)
                    {
                        sb.AppendLine($"                // Value missing -- set the flag bit to indicate absence");
                        sb.AppendLine($"                flagByte{field.FlagIndex} |= 0x{field.FlagMask:X2};");
                    }

                    if (field.HasMissingValue && field.MissingValue is not null)
                    {
                        string lit = FormatLiteral(field.MissingValue, fieldTypeName);
                        sb.AppendLine($"                // Write the missing/default sentinel if we've started writing");
                        sb.AppendLine($"                if (startedWriting)");
                        sb.AppendLine($"                {{");
                        GenerateWriteCall(sb, field, lit, "        ");
                        sb.AppendLine($"                }}");
                    }
                    else
                    {
                        if (flagFieldIndices.Contains(field.FieldIndex))
                        {
                            sb.AppendLine($"                if (startedWriting)");
                            sb.AppendLine($"                {{");
                            GenerateWriteCall(sb, field, $"flagByte{field.FieldIndex}", "        ");
                            sb.AppendLine($"                }}");
                        }
                        else
                        {
                            sb.AppendLine($"                // Write default({csharpType}) if we've started writing");
                            sb.AppendLine($"                if (startedWriting)");
                            sb.AppendLine($"                {{");
                            GenerateWriteCall(sb, field, $"default({csharpType})", "        ");
                            sb.AppendLine($"                }}");
                        }
                    }

                    sb.AppendLine($"            }}");
                }
                else
                {
                    sb.AppendLine($"            if (record.{field.RecordProperty} is not null)");
                    sb.AppendLine($"            {{");
                    sb.AppendLine($"                startedWriting = true;");
                    GenerateWriteCall(sb, field, $"record.{field.RecordProperty}", "    ");
                    sb.AppendLine($"            }}");
                    sb.AppendLine($"            else");
                    sb.AppendLine($"            {{");

                    if (field.HasMissingValue && field.MissingValue is not null)
                    {
                        string lit = FormatLiteral(field.MissingValue, fieldTypeName);
                        sb.AppendLine($"                if (startedWriting)");
                        sb.AppendLine($"                {{");
                        GenerateWriteCall(sb, field, lit, "        ");
                        sb.AppendLine($"                }}");
                    }
                    else
                    {
                        sb.AppendLine($"                // Write null/empty if we've already started writing");
                        sb.AppendLine($"                if (startedWriting)");
                        sb.AppendLine($"                {{");
                        GenerateWriteCall(sb, field, "null!", "        ");
                        sb.AppendLine($"                }}");
                    }

                    sb.AppendLine($"            }}");
                }
            }
            else
            {
                if (flagFieldIndices.Contains(field.FieldIndex))
                {
                    sb.AppendLine($"            // This is a flag byte -- write the computed flag value");
                    sb.AppendLine($"            if (startedWriting)");
                    sb.AppendLine($"            {{");
                    GenerateWriteCall(sb, field, $"flagByte{field.FieldIndex}", "    ");
                    sb.AppendLine($"            }}");
                }
                else
                {
                    var referencingArray = rec.Fields
                        .Where(f => f.ArrayLengthFieldIndex == field.FieldIndex && f.RecordProperty is not null)
                        .FirstOrDefault();

                    if (referencingArray is not null)
                    {
                        string lengthCast = MapToCSharpType(field.FieldTypeName ?? "ushort");
                        sb.AppendLine($"            // Length field for array {referencingArray.RecordProperty}");
                        sb.AppendLine($"            {{");
                        sb.AppendLine($"                {lengthCast} lengthVal{field.FieldIndex} = ({lengthCast})(record.{referencingArray.RecordProperty}?.Length ?? 0);");
                        sb.AppendLine($"                if (lengthVal{field.FieldIndex} > 0) startedWriting = true;");
                        sb.AppendLine($"                if (startedWriting)");
                        sb.AppendLine($"                {{");
                        GenerateWriteCall(sb, field, $"lengthVal{field.FieldIndex}", "        ");
                        sb.AppendLine($"                }}");
                        sb.AppendLine($"            }}");
                    }
                    else
                    {
                        sb.AppendLine($"            // Length/internal field -- no referencing array found");
                    }
                }
            }
        }

        private static void GenerateArrayFieldWrite(StringBuilder sb, RecordInfo rec, FieldInfo field)
        {
            string fieldTypeName = field.FieldTypeName ?? "byte";
            string csharpType = MapToCSharpType(fieldTypeName);

            if (field.RecordProperty is null)
            {
                sb.AppendLine($"            // Array without property -- skip");
                return;
            }

            sb.AppendLine($"            if (record.{field.RecordProperty} is not null && record.{field.RecordProperty}.Length > 0)");
            sb.AppendLine($"            {{");
            sb.AppendLine($"                startedWriting = true;");

            if (field.Kind == FieldKind.NibbleArray)
            {
                sb.AppendLine($"                // Write nibble array");
                sb.AppendLine($"                writer.WriteNibbleArray(record.{field.RecordProperty});");
            }
            else
            {
                string writeMethod = GetArrayWriteMethodName(fieldTypeName);
                sb.AppendLine($"                // Write {csharpType}[] array");
                sb.AppendLine($"                writer.{writeMethod}(record.{field.RecordProperty});");
            }

            sb.AppendLine($"            }}");
        }

        private static void GenerateWriteCall(
            StringBuilder sb, FieldInfo field, string valueExpr, string extraIndent)
        {
            string fieldTypeName = field.FieldTypeName ?? "byte";

            if (field.Kind == FieldKind.String && field.StringLength > 0)
            {
                sb.AppendLine($"            {extraIndent}writer.WriteString({valueExpr}, {field.StringLength});");
            }
            else
            {
                string writeMethod = GetWriteMethodName(fieldTypeName);
                sb.AppendLine($"            {extraIndent}writer.{writeMethod}({valueExpr});");
            }
        }

        private static string MapToCSharpType(string typeName)
        {
            return typeName switch
            {
                "byte"           => "byte",
                "System.Byte"    => "byte",
                "sbyte"          => "sbyte",
                "System.SByte"   => "sbyte",
                "ushort"         => "ushort",
                "System.UInt16"  => "ushort",
                "short"          => "short",
                "System.Int16"   => "short",
                "uint"           => "uint",
                "System.UInt32"  => "uint",
                "int"            => "int",
                "System.Int32"   => "int",
                "ulong"          => "ulong",
                "System.UInt64"  => "ulong",
                "long"           => "long",
                "System.Int64"   => "long",
                "float"          => "float",
                "System.Single"  => "float",
                "double"         => "double",
                "System.Double"  => "double",
                "string"         => "string",
                "System.String"  => "string",
                "System.DateTime" => "DateTime",
                "System.Collections.BitArray" => "BitArray",
                _ => typeName // fallback: use as-is
            };
        }

        private static string GetReadMethodName(string typeName)
        {
            return typeName switch
            {
                "byte" or "System.Byte"       => "ReadByte",
                "sbyte" or "System.SByte"     => "ReadSByte",
                "ushort" or "System.UInt16"   => "ReadUInt16",
                "short" or "System.Int16"     => "ReadInt16",
                "uint" or "System.UInt32"     => "ReadUInt32",
                "int" or "System.Int32"       => "ReadInt32",
                "ulong" or "System.UInt64"    => "ReadUInt64",
                "long" or "System.Int64"      => "ReadInt64",
                "float" or "System.Single"    => "ReadSingle",
                "double" or "System.Double"   => "ReadDouble",
                "string" or "System.String"   => "ReadString",
                "System.DateTime"             => "ReadDateTime",
                "System.Collections.BitArray" => "ReadBitArray",
                _ => throw new NotSupportedException($"Unsupported read type: {typeName}")
            };
        }

        private static string GetArrayReadMethodName(string elementTypeName)
        {
            return elementTypeName switch
            {
                "byte" or "System.Byte"       => "ReadByteArray",
                "sbyte" or "System.SByte"     => "ReadSByteArray",
                "ushort" or "System.UInt16"   => "ReadUInt16Array",
                "short" or "System.Int16"     => "ReadInt16Array",
                "uint" or "System.UInt32"     => "ReadUInt32Array",
                "int" or "System.Int32"       => "ReadInt32Array",
                "ulong" or "System.UInt64"    => "ReadUInt64Array",
                "long" or "System.Int64"      => "ReadInt64Array",
                "float" or "System.Single"    => "ReadSingleArray",
                "double" or "System.Double"   => "ReadDoubleArray",
                "string" or "System.String"   => "ReadStringArray",
                _ => throw new NotSupportedException($"Unsupported array read type: {elementTypeName}")
            };
        }

        private static string GetWriteMethodName(string typeName)
        {
            return typeName switch
            {
                "byte" or "System.Byte"       => "WriteByte",
                "sbyte" or "System.SByte"     => "WriteSByte",
                "ushort" or "System.UInt16"   => "WriteUInt16",
                "short" or "System.Int16"     => "WriteInt16",
                "uint" or "System.UInt32"     => "WriteUInt32",
                "int" or "System.Int32"       => "WriteInt32",
                "ulong" or "System.UInt64"    => "WriteUInt64",
                "long" or "System.Int64"      => "WriteInt64",
                "float" or "System.Single"    => "WriteSingle",
                "double" or "System.Double"   => "WriteDouble",
                "string" or "System.String"   => "WriteString",
                "System.DateTime"             => "WriteDateTime",
                "System.Collections.BitArray" => "WriteBitArray",
                _ => throw new NotSupportedException($"Unsupported write type: {typeName}")
            };
        }

        private static string GetArrayWriteMethodName(string elementTypeName)
        {
            return elementTypeName switch
            {
                "byte" or "System.Byte"       => "WriteByteArray",
                "sbyte" or "System.SByte"     => "WriteSByteArray",
                "ushort" or "System.UInt16"   => "WriteUInt16Array",
                "short" or "System.Int16"     => "WriteInt16Array",
                "uint" or "System.UInt32"     => "WriteUInt32Array",
                "int" or "System.Int32"       => "WriteInt32Array",
                "ulong" or "System.UInt64"    => "WriteUInt64Array",
                "long" or "System.Int64"      => "WriteInt64Array",
                "float" or "System.Single"    => "WriteSingleArray",
                "double" or "System.Double"   => "WriteDoubleArray",
                "string" or "System.String"   => "WriteStringArray",
                _ => throw new NotSupportedException($"Unsupported array write type: {elementTypeName}")
            };
        }

        private static bool IsValueType(string typeName)
        {
            return typeName switch
            {
                "byte" or "System.Byte" => true,
                "sbyte" or "System.SByte" => true,
                "ushort" or "System.UInt16" => true,
                "short" or "System.Int16" => true,
                "uint" or "System.UInt32" => true,
                "int" or "System.Int32" => true,
                "ulong" or "System.UInt64" => true,
                "long" or "System.Int64" => true,
                "float" or "System.Single" => true,
                "double" or "System.Double" => true,
                "System.DateTime" => true,
                _ => false
            };
        }

        private static string FormatLiteral(object? value, string typeName)
        {
            if (value is null) return "null";
            if (value is string s)
            {
                if (s == "__EPOCH__") return "new DateTime(1970, 1, 1)";
                return $"\"{EscapeString(s)}\"";
            }
            if (value is bool b) return b ? "true" : "false";

            if (value is float fv)
            {
                if (float.IsPositiveInfinity(fv)) return "float.PositiveInfinity";
                if (float.IsNegativeInfinity(fv)) return "float.NegativeInfinity";
                if (float.IsNaN(fv))              return "float.NaN";
                return fv.ToString(System.Globalization.CultureInfo.InvariantCulture) + "f";
            }
            if (value is double dv)
            {
                if (double.IsPositiveInfinity(dv)) return "double.PositiveInfinity";
                if (double.IsNegativeInfinity(dv)) return "double.NegativeInfinity";
                if (double.IsNaN(dv))              return "double.NaN";
                return dv.ToString(System.Globalization.CultureInfo.InvariantCulture) + "d";
            }

            return typeName switch
            {
                "byte" or "System.Byte"     => $"(byte){value}",
                "sbyte" or "System.SByte"   => $"(sbyte){value}",
                "ushort" or "System.UInt16" => $"(ushort){value}",
                "short" or "System.Int16"   => $"(short){value}",
                "uint" or "System.UInt32"   => $"{value}u",
                "int" or "System.Int32"     => $"{value}",
                "ulong" or "System.UInt64"  => $"{value}ul",
                "long" or "System.Int64"    => $"{value}L",
                _ => value.ToString() ?? "default"
            };
        }

        private static string EscapeString(string s)
        {
            return s.Replace("\\", "\\\\")
                    .Replace("\"", "\\\"")
                    .Replace("\n", "\\n")
                    .Replace("\r", "\\r")
                    .Replace("\t", "\\t");
        }
    }

    internal enum FieldKind
    {
        Normal,
        String,
        Time,
        Array,
        NibbleArray,
        Flagged,
        FlaggedArray,
        Dependency,
    }

    internal sealed class FieldInfo
    {
        public int FieldIndex { get; }
        public FieldKind Kind { get; }
        public string? FieldTypeName { get; }
        public string? RecordProperty { get; }
        public object? MissingValue { get; }
        public bool HasMissingValue { get; }
        public bool PersistMissingValue { get; }
        public bool IsOptional { get; }
        public int StringLength { get; }
        public int ArrayLengthFieldIndex { get; }
        public int FlagIndex { get; }
        public byte FlagMask { get; }
        public int DependentOnIndex { get; }

        public FieldInfo(
            int FieldIndex, FieldKind Kind, string? FieldTypeName,
            string? RecordProperty, object? MissingValue, bool HasMissingValue,
            bool PersistMissingValue, bool IsOptional, int StringLength,
            int ArrayLengthFieldIndex, int FlagIndex, byte FlagMask,
            int DependentOnIndex)
        {
            this.FieldIndex = FieldIndex;
            this.Kind = Kind;
            this.FieldTypeName = FieldTypeName;
            this.RecordProperty = RecordProperty;
            this.MissingValue = MissingValue;
            this.HasMissingValue = HasMissingValue;
            this.PersistMissingValue = PersistMissingValue;
            this.IsOptional = IsOptional;
            this.StringLength = StringLength;
            this.ArrayLengthFieldIndex = ArrayLengthFieldIndex;
            this.FlagIndex = FlagIndex;
            this.FlagMask = FlagMask;
            this.DependentOnIndex = DependentOnIndex;
        }
    }

    internal sealed class RecordInfo
    {
        public string FullName { get; }
        public string Namespace { get; }
        public string ClassName { get; }
        public List<FieldInfo> Fields { get; }

        public RecordInfo(string FullName, string Namespace, string ClassName, List<FieldInfo> Fields)
        {
            this.FullName = FullName;
            this.Namespace = Namespace;
            this.ClassName = ClassName;
            this.Fields = Fields;
        }
    }
}
