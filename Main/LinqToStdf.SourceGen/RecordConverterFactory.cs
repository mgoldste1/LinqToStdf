// https://github.com/marklio/LinqToStdf

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace LinqToStdf {
    using Attributes;
    using CompiledQuerySupport;
    using LinqToStdf.Records;

    /// <summary>
    /// Enumerates the two kinds of converters that can be generated.
    /// </summary>
    public enum ConverterType
    {
        Converter,
        Unconverter,
    }

    /// <summary>
    /// Manages converter and unconverter delegates for registered
    /// <see cref="RecordType">RecordTypes</see>.
    /// </summary>
    /// <seealso cref="FieldLayoutAttribute"/>
    public class RecordConverterFactory {

        public event Action<ConverterType, Type>? ConverterGenerated;

        public RecordConverterFactory() : this((RecordsAndFields?)null) { }

        internal RecordConverterFactory(RecordsAndFields? recordsAndFields) {
            _RecordsAndFields = recordsAndFields;
            _Converters = new Dictionary<RecordType, Converter<UnknownRecord, StdfRecord>>();
            _Unconverters = new Dictionary<Type, Func<StdfRecord, Endian, UnknownRecord>>();
        }

        /// <summary>
        /// Creates a factory that shares registrations with another factory.
        /// </summary>
        public RecordConverterFactory(RecordConverterFactory factoryToClone)
        {
            _Converters = new Dictionary<RecordType, Converter<UnknownRecord, StdfRecord>>(factoryToClone._Converters);
            _Unconverters = new Dictionary<Type, Func<StdfRecord, Endian, UnknownRecord>>(factoryToClone._Unconverters);
        }

        readonly Dictionary<RecordType, Converter<UnknownRecord, StdfRecord>> _Converters;

        readonly Dictionary<Type, Func<StdfRecord, Endian, UnknownRecord>> _Unconverters;

        readonly RecordsAndFields? _RecordsAndFields;

        // Unused; kept for API compatibility.
        public bool Debug { get; set; }

        public void RegisterRecordType(RecordType recordType, Type type) {
            var converter = CreateConverterForType(type);
            var unconverter = CreateUnconverterForType(type);
            RegisterRecordConverter(recordType, converter);
            RegisterRecordUnconverter(type, unconverter);
        }

        public void RegisterRecordConverter(RecordType recordType, Converter<UnknownRecord, StdfRecord> converter)
        {
            _Converters[recordType] = converter;
        }

        public void RegisterRecordUnconverter(Type type, Func<StdfRecord, Endian, UnknownRecord> unconverter)
        {
            _Unconverters[type] = unconverter;
        }

        public Converter<UnknownRecord, StdfRecord> GetConverter(RecordType recordType) {
            if (_Converters.TryGetValue(recordType, out var converter))
            {
                return converter;
            }
            return (r) => r;
        }

        public Func<StdfRecord, Endian, UnknownRecord> GetUnconverter(Type type)
        {
            if (type == typeof(UnknownRecord))
            {
                return (r, e) =>
                {
                    var ur = (UnknownRecord)r;
                    if (ur.Endian != e)
                    {
                        throw new InvalidOperationException(Resources.UnconvertEndianMismatch);
                    }
                    return ur;
                };
            }
            else if (_Unconverters.TryGetValue(type, out var unconverter))
            {
                return unconverter;
            }
            else
            {
                throw new InvalidOperationException(string.Format(Resources.NoRegisteredUnconverter, type));
            }
        }

        public StdfRecord Convert(UnknownRecord unknownRecord) {
            return GetConverter(unknownRecord.RecordType)(unknownRecord);
        }

        public UnknownRecord Unconvert(StdfRecord record, Endian endian) {
            return GetUnconverter(record.GetType())(record, endian);
        }

        #region CreateConverterForType (fallback)

        Converter<UnknownRecord, StdfRecord> CreateConverterForType(Type type) {
            if (!typeof(StdfRecord).IsAssignableFrom(type)) {
                throw new InvalidOperationException(string.Format(Resources.ConverterTargetNotStdfRecord, type));
            }

            if (_RecordsAndFields != null && !_RecordsAndFields.TypeHasFields(type)) {
                return (ur) => new SkippedRecord(type);
            }

            Converter<UnknownRecord, StdfRecord>? converter = null;
            return (ur) => {
                if (converter == null)
                {
                    converter = BuildRuntimeConverter(type);
                }
                return converter(ur);
            };
        }

        private Converter<UnknownRecord, StdfRecord> BuildRuntimeConverter(Type type)
        {
            var fields = GetFieldLayoutsAndAssignments(type);

            return (UnknownRecord ur) =>
            {
                var record = (StdfRecord)(Activator.CreateInstance(type)
                    ?? throw new InvalidOperationException($"Could not create instance of {type}"));

                ur.EnsureConvertibleTo(record);

                using var reader = ur.GetBinaryReaderForContent();

                var fieldValues = new Dictionary<int, object?>();

                foreach (var (attr, prop) in fields)
                {
                    if (attr is Attributes.DependencyProperty) continue;

                    if (reader.AtEndOfStream) break;

                    var fieldType = attr.FieldType
                        ?? throw new InvalidOperationException($"Field {attr.FieldIndex} has no FieldType");

                    object? value;

                    if (attr is ArrayFieldLayoutAttribute arrayAttr)
                    {
                        var lengthObj = fieldValues.GetValueOrDefault(arrayAttr.ArrayLengthFieldIndex);
                        int length = System.Convert.ToInt32(lengthObj ?? 0);
                        if (length == 0)
                        {
                            fieldValues[attr.FieldIndex] = null;
                            continue;
                        }

                        bool isNibble = attr is NibbleArrayFieldLayoutAttribute;
                        value = ReadArrayValue(reader, fieldType, length, isNibble);
                    }
                    else if (attr is StringFieldLayoutAttribute strAttr && strAttr.Length > 0)
                    {
                        value = reader.ReadString(strAttr.Length);
                    }
                    else
                    {
                        value = ReadScalarValue(reader, fieldType);
                    }

                    fieldValues[attr.FieldIndex] = value;

                    if (prop is null) continue;

                    if (attr is IFlaggedFieldLayout flagged)
                    {
                        var flagObj = fieldValues.GetValueOrDefault(flagged.FlagIndex);
                        byte flagByte = System.Convert.ToByte(flagObj ?? 0);
                        if ((flagByte & flagged.FlagMask) != 0)
                            continue;
                    }
                    else if (attr.MissingValue is not null && !attr.PersistMissingValue)
                    {
                        if (value is not null && value.Equals(attr.MissingValue))
                            continue;
                    }

                    SetPropertyValue(prop, record, value, fieldType);
                }

                ConverterGenerated?.Invoke(ConverterType.Converter, type);
                return record;
            };
        }

        #endregion

        #region CreateUnconverterForType (fallback)

        Func<StdfRecord, Endian, UnknownRecord> CreateUnconverterForType(Type type)
        {
            if (!typeof(StdfRecord).IsAssignableFrom(type))
            {
                throw new InvalidOperationException(string.Format(Resources.ConverterTargetNotStdfRecord, type));
            }

            Func<StdfRecord, Endian, UnknownRecord>? unconverter = null;
            return (r, e) =>
            {
                if (unconverter == null)
                {
                    unconverter = BuildRuntimeUnconverter(type);
                }
                return unconverter(r, e);
            };
        }

        private Func<StdfRecord, Endian, UnknownRecord> BuildRuntimeUnconverter(Type type)
        {
            var fields = GetFieldLayoutsAndAssignments(type);

            return (StdfRecord rec, Endian endian) =>
            {
                using var ms = new System.IO.MemoryStream();
                var writer = new BinaryWriter(ms, endian, writeBackwards: true);

                bool startedWriting = false;
                var fieldLocals = new Dictionary<int, object?>();

                for (int i = fields.Count - 1; i >= 0; i--)
                {
                    var (attr, prop) = fields[i];
                    if (attr is Attributes.DependencyProperty) continue;

                    var fieldType = attr.FieldType
                        ?? throw new InvalidOperationException($"Field {attr.FieldIndex} has no FieldType");

                    object? value = null;
                    bool hasValue = false;

                    if (prop is not null)
                    {
                        value = prop.GetValue(rec);
                        hasValue = value is not null;

                        if (hasValue && prop.PropertyType.IsGenericType
                            && prop.PropertyType.GetGenericTypeDefinition() == typeof(Nullable<>))
                        {
                        }
                    }

                    if (hasValue)
                    {
                        startedWriting = true;
                        fieldLocals[attr.FieldIndex] = value;
                        WriteValue(writer, value!, fieldType, attr);
                    }
                    else if (startedWriting)
                    {
                        if (attr.MissingValue is not null)
                        {
                            WriteValue(writer, attr.MissingValue, fieldType, attr);
                        }
                        else if (fieldType.IsValueType)
                        {
                            var defaultVal = Activator.CreateInstance(fieldType)!;
                            WriteValue(writer, defaultVal, fieldType, attr);
                        }
                        else
                        {
                            WriteValue(writer, null!, fieldType, attr);
                        }
                    }
                }

                byte[] content = ms.ToArray();
                Array.Reverse(content);

                ConverterGenerated?.Invoke(ConverterType.Unconverter, type);
                return new UnknownRecord(rec.RecordType, content, endian);
            };
        }

        #endregion

        private static object ReadScalarValue(BinaryReader reader, Type fieldType)
        {
            if (fieldType == typeof(byte))       return reader.ReadByte();
            if (fieldType == typeof(sbyte))      return reader.ReadSByte();
            if (fieldType == typeof(ushort))     return reader.ReadUInt16();
            if (fieldType == typeof(short))      return reader.ReadInt16();
            if (fieldType == typeof(uint))       return reader.ReadUInt32();
            if (fieldType == typeof(int))        return reader.ReadInt32();
            if (fieldType == typeof(ulong))      return reader.ReadUInt64();
            if (fieldType == typeof(long))       return reader.ReadInt64();
            if (fieldType == typeof(float))      return reader.ReadSingle();
            if (fieldType == typeof(double))     return reader.ReadDouble();
            if (fieldType == typeof(string))     return reader.ReadString();
            if (fieldType == typeof(DateTime))   return reader.ReadDateTime();
            if (fieldType == typeof(System.Collections.BitArray)) return reader.ReadBitArray();
            throw new NotSupportedException($"Unsupported scalar type: {fieldType}");
        }

        private static object ReadArrayValue(BinaryReader reader, Type elementType, int length, bool isNibble)
        {
            if (isNibble) return reader.ReadNibbleArray(length);
            if (elementType == typeof(byte))    return reader.ReadByteArray(length);
            if (elementType == typeof(sbyte))   return reader.ReadSByteArray(length);
            if (elementType == typeof(ushort))  return reader.ReadUInt16Array(length);
            if (elementType == typeof(short))   return reader.ReadInt16Array(length);
            if (elementType == typeof(uint))    return reader.ReadUInt32Array(length);
            if (elementType == typeof(int))     return reader.ReadInt32Array(length);
            if (elementType == typeof(ulong))   return reader.ReadUInt64Array(length);
            if (elementType == typeof(long))    return reader.ReadInt64Array(length);
            if (elementType == typeof(float))   return reader.ReadSingleArray(length);
            if (elementType == typeof(double))  return reader.ReadDoubleArray(length);
            if (elementType == typeof(string))  return reader.ReadStringArray(length);
            throw new NotSupportedException($"Unsupported array element type: {elementType}");
        }

        private static void WriteValue(BinaryWriter writer, object value, Type fieldType, FieldLayoutAttribute attr)
        {
            if (attr is ArrayFieldLayoutAttribute)
            {
                var arrayType = fieldType.MakeArrayType();
                WriteArrayValue(writer, value, fieldType, attr is NibbleArrayFieldLayoutAttribute);
                return;
            }

            if (attr is StringFieldLayoutAttribute strAttr && strAttr.Length > 0)
            {
                writer.WriteString((string)value, strAttr.Length);
                return;
            }

            WriteScalarValue(writer, value, fieldType);
        }

        private static void WriteScalarValue(BinaryWriter writer, object value, Type fieldType)
        {
            if (fieldType == typeof(byte))       { writer.WriteByte((byte)value); return; }
            if (fieldType == typeof(sbyte))      { writer.WriteSByte((sbyte)value); return; }
            if (fieldType == typeof(ushort))     { writer.WriteUInt16((ushort)value); return; }
            if (fieldType == typeof(short))      { writer.WriteInt16((short)value); return; }
            if (fieldType == typeof(uint))       { writer.WriteUInt32((uint)value); return; }
            if (fieldType == typeof(int))        { writer.WriteInt32((int)value); return; }
            if (fieldType == typeof(ulong))      { writer.WriteUInt64((ulong)value); return; }
            if (fieldType == typeof(long))       { writer.WriteInt64((long)value); return; }
            if (fieldType == typeof(float))      { writer.WriteSingle((float)value); return; }
            if (fieldType == typeof(double))     { writer.WriteDouble((double)value); return; }
            if (fieldType == typeof(string))     { writer.WriteString((string)value); return; }
            if (fieldType == typeof(DateTime))   { writer.WriteDateTime((DateTime)value); return; }
            if (fieldType == typeof(System.Collections.BitArray)) { writer.WriteBitArray((System.Collections.BitArray)value); return; }
            throw new NotSupportedException($"Unsupported write type: {fieldType}");
        }

        private static void WriteArrayValue(BinaryWriter writer, object value, Type elementType, bool isNibble)
        {
            if (isNibble) { writer.WriteNibbleArray((byte[])value); return; }
            if (elementType == typeof(byte))    { writer.WriteByteArray((byte[])value); return; }
            if (elementType == typeof(sbyte))   { writer.WriteSByteArray((sbyte[])value); return; }
            if (elementType == typeof(ushort))  { writer.WriteUInt16Array((ushort[])value); return; }
            if (elementType == typeof(short))   { writer.WriteInt16Array((short[])value); return; }
            if (elementType == typeof(uint))    { writer.WriteUInt32Array((uint[])value); return; }
            if (elementType == typeof(int))     { writer.WriteInt32Array((int[])value); return; }
            if (elementType == typeof(ulong))   { writer.WriteUInt64Array((ulong[])value); return; }
            if (elementType == typeof(long))    { writer.WriteInt64Array((long[])value); return; }
            if (elementType == typeof(float))   { writer.WriteSingleArray((float[])value); return; }
            if (elementType == typeof(double))  { writer.WriteDoubleArray((double[])value); return; }
            if (elementType == typeof(string))  { writer.WriteStringArray((string[])value); return; }
            throw new NotSupportedException($"Unsupported array write type: {elementType}");
        }

        private static void SetPropertyValue(PropertyInfo prop, object target, object? value, Type fieldType)
        {
            if (value is not null && fieldType.IsValueType)
            {
                var nullableType = typeof(Nullable<>).MakeGenericType(fieldType);
                if (prop.PropertyType == nullableType)
                {
                    value = Activator.CreateInstance(nullableType, value);
                }
            }
            prop.SetValue(target, value);
        }

        private static List<(FieldLayoutAttribute attr, PropertyInfo? prop)> GetFieldLayoutsAndAssignments(Type recordType)
        {
            var attributes = recordType.GetCustomAttributes(typeof(FieldLayoutAttribute), true)
                .Cast<FieldLayoutAttribute>()
                .OrderBy(a => a.FieldIndex)
                .ToList();

            for (int i = 0; i < attributes.Count; i++)
            {
                if (attributes[i].FieldIndex != i)
                    throw new NonconsecutiveFieldIndexException(recordType);
            }

            return attributes.Select(a =>
            {
                PropertyInfo? prop = a.RecordProperty is null
                    ? null
                    : recordType.GetProperty(a.RecordProperty);
                return (a, prop);
            }).ToList();
        }
    }
}
