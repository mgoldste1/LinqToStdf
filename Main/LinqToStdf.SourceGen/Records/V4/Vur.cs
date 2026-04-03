// https://github.com/marklio/LinqToStdf

namespace LinqToStdf.Records.V4 {
    using Attributes;

    public enum VurFormat {
        Standard,
        V93K
    }

    ///<summary> Version Update Record [0-30] </summary>
    ///<remarks>
    ///     <para>Function:  <br> Version update Record is used to identify the updates over version V4.
    ///                           Presence of this record indicates that the file may contain records defined by the new standard.</br></para>
    ///     <para>Frequency: <br> * One for each extension to STDF V4 used.</br></para>
    ///     <para>Location:  <br> Just before the MIR.</br></para>
    ///     <para>Note:      <br> V93K testers write VURs as a count byte + array of strings.
    ///                           OSAT/spec-compliant testers write a single C*n string. Both formats are supported.
    ///                           The <see cref="Format"/> property tracks which wire format was detected on read,
    ///                           ensuring correct round-trip on write.</br></para></remarks>

    [FieldLayout(FieldIndex = 0, FieldType = typeof(byte)),
     ArrayFieldLayout(FieldIndex = 1, FieldType = typeof(string), ArrayLengthFieldIndex = 0, RecordProperty = "UpdateVersionName", NameInSpec = "UPD_NAM")]
    public partial class Vur : StdfRecord {
        public override string FullName => "Version Update Record";
        public override RecordType RecordType => new RecordType(0, 30);

        /// <summary>
        /// The wire format detected on read, or chosen for write.
        /// Defaults to <see cref="VurFormat.Standard"/> (spec-compliant).
        /// </summary>
        public VurFormat Format { get; set; } = VurFormat.Standard;

        /// <summary>
        ///     <br>Update Version Name(s)</br>
        ///     <br>UPD_NAM (C*n)</br></summary>
        /// <remarks>
        ///     Standard format uses a single element. V93K format may have multiple.
        ///     The spec says this field contains the version update name, e.g. "V4-2007".
        /// </remarks>
        public string[]? UpdateVersionName { get; set; }


        /// <summary>
        /// Reads a VUR record, auto-detecting whether it is spec-compliant (single C*n)
        /// or V93K (count byte + array of C*n).
        /// </summary>
        /// <remarks>
        /// Detection heuristic: in spec-compliant format the first byte is the string
        /// length, so the total payload is exactly <c>1 + content[0]</c> bytes.
        /// If that equation holds, we treat it as spec-compliant.
        /// Otherwise we try V93K (count + string array).
        /// </remarks>
        internal static Vur ConvertToVur(UnknownRecord unknownRecord)
        {
            var vur = new Vur();
            var content = unknownRecord.Content;

            if (content.Length == 0) {
                vur.UpdateVersionName = null;
                return vur;
            }

            // Spec-compliant: first byte is string length, total = 1 + length
            if (content.Length == 1 + content[0]) {
                using var reader = new BinaryReader(
                    new MemoryStream(content), unknownRecord.Endian, true);
                string s = reader.ReadString();
                vur.UpdateVersionName = s.Length > 0 ? new[] { s } : null;
                return vur;
            }

            // Try V93K format
            try {
                using var reader = new BinaryReader(
                    new MemoryStream(content), unknownRecord.Endian, true);
                byte count = reader.ReadByte();
                if (count > 0) {
                    var strings = reader.ReadStringArray(count);
                    if (reader.AtEndOfStream) {
                        vur.Format = VurFormat.V93K;
                        vur.UpdateVersionName = strings;
                        return vur;
                    }
                }
            }
            catch {
            }

            // Fallback: single string
            using (var reader = new BinaryReader(
                new MemoryStream(content), unknownRecord.Endian, true)) {
                string s = reader.ReadString();
                vur.UpdateVersionName = s.Length > 0 ? new[] { s } : null;
            }
            return vur;
        }

        internal static UnknownRecord ConvertFromVur(StdfRecord record, Endian endian) {
            var vur = (Vur)record;
            using var stream = new MemoryStream();
            var writer = new BinaryWriter(stream, endian, false);

            // Promote to V93K if multiple strings
            if (vur.Format == VurFormat.Standard && vur.UpdateVersionName is { Length: > 1 })
                vur.Format = VurFormat.V93K;

            switch (vur.Format) {
                case VurFormat.V93K: {
                    byte count = (byte)(vur.UpdateVersionName?.Length ?? 0);
                    writer.WriteByte(count);
                    if (vur.UpdateVersionName != null) {
                        foreach (var s in vur.UpdateVersionName)
                            writer.WriteString(s);
                    }
                    break;
                }
                case VurFormat.Standard:
                default: {
                    if (vur.UpdateVersionName is { Length: > 0 })
                        writer.WriteString(vur.UpdateVersionName[0]);
                    else
                        writer.WriteString(null);
                    break;
                }
            }

            return new UnknownRecord(vur.RecordType, stream.ToArray(), endian);
        }
    }
}
