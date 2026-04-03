// (c) Copyright Mark Miller.
// This source is subject to the Microsoft Public License.
// See http://www.microsoft.com/resources/sharedsource/licensingbasics/sharedsourcelicenses.mspx.
// All other rights reserved.
using LinqToStdf.Records;
using LinqToStdf.Records.V4;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Text;
using System.Xml;
using System.Xml.Serialization;
using Microsoft.Extensions.Logging;

namespace LinqToStdf {

    /// <summary>
    /// Abstract stdf record type
    /// </summary>
    public abstract class StdfRecord : IRecordContext {

        /// <summary>
        /// Optional logger shared by all source-generated converters.
        /// When set, Trace-level messages are emitted during record conversion.
        /// No allocation occurs when null or when Trace is disabled.
        /// </summary>
        [JsonIgnore]
        [XmlIgnore]
        public static ILogger? Logger { get; set; }

        /// <summary>
        /// Returns the name of the record, which is set on each record.
        /// </summary>
        [JsonProperty(Order = -9)]
        public virtual string FullName { get => "UNKNOWN"; }
        [JsonProperty(Order = -20)]
        public string ShortRecName
        {
            get
            {
                return this.GetType().Name;
            }
        }
        /// <summary>
        /// The <see cref="RecordType"/> of the instance
        /// </summary>
        [JsonIgnore]
        public abstract RecordType RecordType { get; }

        /// <summary>
        /// this allows you to group up on the record type without it bombing out. helpful for creating summaries of the contents in an stdf file
        /// </summary>
        /// <returns></returns>
        public RecordType GetRecordType_Safe()
        {
            try
            {
                return RecordType;
            }
            catch
            {
                if (this.GetType() == typeof(StartOfStreamRecord))
                    return new RecordType(254, 254);
                else if (this.GetType() == typeof(EndOfStreamRecord))
                    return new RecordType(254, 255);
                else
                    return new RecordType(255, 255);
            }
        }
        /// <summary>
        /// Reference to the "owning" StdfFile.
        /// </summary>
        [JsonIgnore]
        [XmlIgnore]
        public StdfFile StdfFile {
            get { return _StdfFile ?? throw new InvalidOperationException("StdfFile has not yet been set."); } set { _StdfFile = value; } }
        StdfFile? _StdfFile = null;

        /// <summary>
        /// Indicates whether this record should be considered for persisting to a file.
        /// </summary>
        [XmlIgnore]
        [JsonIgnore]
        public virtual bool IsWritable { get { return true; } }

        [XmlIgnore]
        [JsonIgnore]
        ulong _OffsetData;

        /// <summary>
        /// The mask used for the offset data. (we're reserving the 2 highest bits)
        /// </summary>
        [XmlIgnore]
        [JsonIgnore]
        static readonly ulong _OffsetMask = 0x3fffffffffffffff;

        /// <summary>
        /// The file/stream offset of this record's header
        /// </summary>
        /// 
        [JsonIgnore]
        public long Offset {
            get { return (long)(_OffsetData & _OffsetMask); }
            set {
                if (value < 0) {
                    throw new ArgumentOutOfRangeException("value", "Offset must be >= 0");
                }
                if (value >= (long)_OffsetMask) {
                    throw new ArgumentOutOfRangeException("value", "The offset is to large to be stored in an StdfRecord.");
                }
                _OffsetData = (~_OffsetMask & _OffsetData) | (_OffsetMask & (ulong)value);
            }
        }

        /// <summary>
        /// The mask used for the synthesized bit
        /// </summary>
        static readonly ulong _SynthesizedMask = 0x8000000000000000;

        /// <summary>
        /// Indicates whether or not this record was synthesized
        /// </summary>
        [XmlIgnore]
        [JsonIgnore]
        public bool Synthesized {
            get { return (_SynthesizedMask & _OffsetData) != 0; }
            set { _OffsetData = value ? _OffsetData | _SynthesizedMask : _OffsetData & ~_SynthesizedMask; }
        }

        public JsonWriter ConvertToJSON(JsonSerializer jsonSerialize, JsonWriter jw)
        {
            jsonSerialize.Serialize(jw, this, this.GetType());
            return jw;
        }
        public XmlWriter ConvertToXML(XmlWriter xw)
        {
            XmlSerializer xs = new XmlSerializer(this.GetType());
            xs.Serialize(xw, this);
            return xw;
        }
    }
}
