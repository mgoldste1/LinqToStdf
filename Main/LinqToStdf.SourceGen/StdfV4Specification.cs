// https://github.com/marklio/LinqToStdf

using System;
using System.Collections.Generic;
using Microsoft.Extensions.Logging;

namespace LinqToStdf
{
    using Records.V4;

    /// <summary>
    /// Encapsulates the registration of V4 STDF record converters.
    ///
    /// SOURCE GENERATOR EDITION:
    /// The majority of converters are now generated at compile time by the
    /// <see cref="SourceGenConverters.GeneratedRegistration"/> class.
    /// This method only registers the hand-written (custom) converters for
    /// records that are too complex for attribute-based generation (Gdr, Vur,
    /// Plr).
    /// </summary>
    public static class StdfV4Specification
    {
        public static List<RecordType> ExcludedTypes = new List<RecordType>();

        public static void RegisterRecords(RecordConverterFactory converterFactory, ILogger? logger = null)
        {
            if (converterFactory == null)
            {
                throw new ArgumentNullException("converterFactory");
            }

            // =================================================================
            // STEP 1: Register ALL source-generated converters.
            // These were produced at compile time by the Roslyn source generator
            // and cover every record type that is decorated with
            // FieldLayoutAttribute (or its subclasses).
            // =================================================================
            SourceGenConverters.GeneratedRegistration.RegisterAll(converterFactory, logger, ExcludedTypes);

            // =================================================================
            // STEP 2: Override with hand-written (custom) converters for records
            // that require special processing logic.
            // =================================================================

            // VUR: Some sorting tools write VURs differently from the spec.
            // Some contain a string, others a string array.  The custom
            // converter handles both variants.
            Register_CustomConverter(converterFactory, new RecordType(0, 30), Vur.ConvertToVur);
            Register_CustomUnConverter(converterFactory, new RecordType(0, 30), typeof(Vur), Vur.ConvertFromVur);

            // PLR: Pin List Record has a complex layout that cannot be
            // described by the standard field layout attributes.
            Register_CustomConverter(converterFactory, new RecordType(1, 63), Plr.ConvertToPlr);
            Register_CustomUnConverter(converterFactory, new RecordType(1, 63), typeof(Plr), Plr.ConvertFromPlr);

            // GDR: Generic Data Record uses a variable-length tagged-value
            // encoding that is fundamentally different from fixed-layout records.
            Register_CustomConverter(converterFactory, new RecordType(50, 10), Gdr.ConvertToGdr);
            Register_CustomUnConverter(converterFactory, new RecordType(50, 10), typeof(Gdr), Gdr.ConvertFromGdr);

            // EPS: End Program Section has no fields (marker record).
            // The source generator skips it because there are no field layout
            // attributes, so we register trivial converter/unconverter here.
            Register_CustomConverter(converterFactory, new RecordType(20, 20),
                ur => new Eps());
            Register_CustomUnConverter(converterFactory, new RecordType(20, 20), typeof(Eps),
                (rec, endian) => new UnknownRecord(rec.RecordType, Array.Empty<byte>(), endian));
        }

        private static void Register_CustomConverter(
            RecordConverterFactory converterFactory,
            RecordType rType,
            Converter<UnknownRecord, StdfRecord> converter)
        {
            if (!ExcludedTypes.Contains(rType))
                converterFactory.RegisterRecordConverter(rType, converter);
        }

        private static void Register_CustomUnConverter(
            RecordConverterFactory converterFactory,
            RecordType rType,
            Type t,
            Func<StdfRecord, Endian, UnknownRecord> unconverter)
        {
            if (!ExcludedTypes.Contains(rType))
                converterFactory.RegisterRecordUnconverter(t, unconverter);
        }
    }
}
