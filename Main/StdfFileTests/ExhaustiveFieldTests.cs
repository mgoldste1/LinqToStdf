using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using LinqToStdf;
using LinqToStdf.Records.V4;

namespace StdfFileTests
{
    /// <summary>
    /// Exhaustive per-record round-trip tests for EVERY source-generated record type.
    /// Each test populates all fields, writes the record to a MemoryStream via
    /// StdfFileWriter, reads it back with StdfFile, and compares every property
    /// via reflection.  Both Big and Little endian are tested where meaningful.
    /// </summary>
    [TestClass]
    public class ExhaustiveFieldTests
    {
        // =================================================================
        // FAR – File Attributes Record
        // =================================================================

        [TestMethod]
        public void Far_AllFields_RoundTrip()
        {
            var far = new Far { CpuType = 2, StdfVersion = 4 };
            RoundTrip(far, Endian.Little);
            far.CpuType = 1;
            RoundTrip(far, Endian.Big);
        }

        // =================================================================
        // ATR – Audit Trail Record
        // =================================================================

        [TestMethod]
        public void Atr_AllFields_RoundTrip()
        {
            var atr = new Atr
            {
                ModifiedTime = new DateTime(2024, 1, 15, 8, 30, 0),
                CommandLine = "filter --trim --output result.stdf",
            };
            RoundTrip(atr, Endian.Big);
            RoundTrip(atr, Endian.Little);
        }

        [TestMethod]
        public void Atr_Empty_RoundTrip()
        {
            RoundTrip(new Atr(), Endian.Big);
        }

        // =================================================================
        // MIR – Master Information Record (38 fields – most in the spec)
        // =================================================================

        [TestMethod]
        public void Mir_AllFields_RoundTrip()
        {
            var mir = new Mir
            {
                SetupTime = new DateTime(2024, 6, 15, 10, 30, 0),
                StartTime = new DateTime(2024, 6, 15, 10, 31, 0),
                StationNumber = 5,
                ModeCode = "P",
                RetestCode = "N",
                ProtectionCode = "A",
                BurnInTime = 120,
                CommandModeCode = "C",
                LotId = "LOT123",
                PartType = "CHIP_A",
                NodeName = "TESTER01",
                TesterType = "J750",
                JobName = "myjob",
                JobRevision = "1.0",
                SublotId = "SUBLOT_A",
                OperatorName = "OP01",
                ExecType = "TURBO",
                ExecVersion = "2.3.1",
                TestCode = "CP1",
                TestTemperature = "25C",
                UserText = "hello world",
                AuxiliaryFile = "aux.dat",
                PackageType = "BGA",
                FamilyId = "FAM01",
                DateCode = "2024",
                FacilityId = "FAB_A",
                FloorId = "FL1",
                ProcessId = "PROC_X",
                OperationFrequency = "100MHz",
                SpecificationName = "SPEC_1",
                SpecificationVersion = "v2",
                FlowId = "FLOW_1",
                SetupId = "SETUP_1",
                DesignRevision = "REV_B",
                EngineeringId = "ENG_01",
                RomCode = "ROM_A",
                SerialNumber = "SN00001",
                SupervisorName = "SUPER",
            };
            RoundTrip(mir, Endian.Big);
        }

        // =================================================================
        // MRR – Master Results Record
        // =================================================================

        [TestMethod]
        public void Mrr_AllFields_RoundTrip()
        {
            var mrr = new Mrr
            {
                FinishTime = new DateTime(2024, 6, 15, 18, 0, 0),
                DispositionCode = "P",
                UserDescription = "All tests passed",
                ExecDescription = "Completed normally",
            };
            RoundTrip(mrr, Endian.Big);
        }

        [TestMethod]
        public void Mrr_Empty_RoundTrip()
        {
            RoundTrip(new Mrr(), Endian.Big);
        }

        // =================================================================
        // PCR – Part Count Record
        // =================================================================

        [TestMethod]
        public void Pcr_AllFields_RoundTrip()
        {
            var pcr = new Pcr
            {
                HeadNumber = 1,
                SiteNumber = 3,
                PartCount = 5000,
                RetestCount = 50,
                AbortCount = 2,
                GoodCount = 4900,
                FunctionalCount = 4850,
            };
            RoundTrip(pcr, Endian.Big);
            RoundTrip(pcr, Endian.Little);
        }

        [TestMethod]
        public void Pcr_BoundaryValues_RoundTrip()
        {
            var pcr = new Pcr
            {
                HeadNumber = 255,
                SiteNumber = 255,
                PartCount = uint.MaxValue - 1,
                RetestCount = uint.MaxValue - 1,
                AbortCount = uint.MaxValue - 1,
                GoodCount = uint.MaxValue - 1,
                FunctionalCount = uint.MaxValue - 1,
            };
            RoundTrip(pcr, Endian.Big);
            RoundTrip(pcr, Endian.Little);

            var pcr0 = new Pcr
            {
                HeadNumber = 0,
                SiteNumber = 0,
                PartCount = 0,
            };
            RoundTrip(pcr0, Endian.Big);
        }

        // =================================================================
        // HBR – Hardware Bin Record
        // =================================================================

        [TestMethod]
        public void Hbr_AllFields_RoundTrip()
        {
            var hbr = new Hbr
            {
                HeadNumber = 1,
                SiteNumber = 2,
                BinNumber = 1,
                BinCount = 4500,
                BinPassFail = "P",
                BinName = "GOOD_BIN",
            };
            RoundTrip(hbr, Endian.Big);
            RoundTrip(hbr, Endian.Little);
        }

        // =================================================================
        // SBR – Software Bin Record
        // =================================================================

        [TestMethod]
        public void Sbr_AllFields_RoundTrip()
        {
            var sbr = new Sbr
            {
                HeadNumber = 1,
                SiteNumber = 2,
                BinNumber = 10,
                BinCount = 300,
                BinPassFail = "F",
                BinName = "LEAKAGE_FAIL",
            };
            RoundTrip(sbr, Endian.Big);
            RoundTrip(sbr, Endian.Little);
        }

        // =================================================================
        // PMR – Pin Map Record
        // =================================================================

        [TestMethod]
        public void Pmr_AllFields_RoundTrip()
        {
            var pmr = new Pmr
            {
                PinIndex = 42,
                ChannelType = 3,
                ChannelName = "CH_A1",
                PhysicalName = "PIN_VCC",
                LogicalName = "VCC_CORE",
                HeadNumber = 1,
                SiteNumber = 1,
            };
            RoundTrip(pmr, Endian.Big);
        }

        [TestMethod]
        public void Pmr_MinimalFields_RoundTrip()
        {
            var pmr = new Pmr { PinIndex = 1 };
            RoundTrip(pmr, Endian.Big);
        }

        // =================================================================
        // PGR – Pin Group Record
        // =================================================================

        [TestMethod]
        public void Pgr_AllFields_RoundTrip()
        {
            var pgr = new Pgr
            {
                GroupIndex = 32768,
                GroupName = "ADDR_BUS",
                PinIndexes = new ushort[] { 1, 2, 3, 4, 5, 6, 7, 8 },
            };
            RoundTrip(pgr, Endian.Big);
        }

        [TestMethod]
        public void Pgr_Empty_RoundTrip()
        {
            var pgr = new Pgr { GroupIndex = 32769 };
            RoundTrip(pgr, Endian.Big);
        }

        // =================================================================
        // PLR – Pin List Record (hand-written converter)
        // =================================================================

        [TestMethod]
        public void Plr_AllFields_RoundTrip()
        {
            var plr = new Plr
            {
                GroupIndexes = new ushort[] { 32768, 32769 },
                GroupModes = new ushort[] { 0, 1 },
                GroupRadixes = new byte[] { 2, 10 },
                ProgramStatesRight = new[] { "H", "L" },
                ReturnStatesRight = new[] { "H", "X" },
                ProgramStatesLeft = new[] { "", "" },
                ReturnStatesLeft = new[] { "", "" },
            };
            RoundTrip(plr, Endian.Big);
        }

        [TestMethod]
        public void Plr_Minimal_RoundTrip()
        {
            var plr = new Plr { GroupIndexes = new ushort[] { 32770 } };
            RoundTrip(plr, Endian.Big);
        }

        // =================================================================
        // RDR – Retest Data Record
        // =================================================================

        [TestMethod]
        public void Rdr_AllFields_RoundTrip()
        {
            var rdr = new Rdr { RetestBins = new ushort[] { 1, 2, 5, 10 } };
            RoundTrip(rdr, Endian.Big);
            RoundTrip(rdr, Endian.Little);
        }

        [TestMethod]
        public void Rdr_Empty_RoundTrip()
        {
            RoundTrip(new Rdr(), Endian.Big);
        }

        // =================================================================
        // SDR – Site Description Record (20 fields)
        // =================================================================

        [TestMethod]
        public void Sdr_AllFields_RoundTrip()
        {
            var sdr = new Sdr
            {
                HeadNumber = 1,
                SiteGroup = 1,
                SiteCount = 4,
                SiteNumbers = new byte[] { 0, 1, 2, 3 },
                HandlerType = "PROBER_X",
                HandlerId = "PRB_001",
                CardType = "HSD_CARD",
                CardId = "CARD_42",
                LoadboardType = "LB_UNIVERSAL",
                LoadboardId = "LB_007",
                DibType = "DIB_PROD",
                DibId = "DIB_99",
                CableType = "COAX_50",
                CableId = "CBL_A",
                ContactorType = "POGO",
                ContactorId = "CTR_01",
                LaserType = "UV_355",
                LaserId = "LAS_001",
                ExtraType = "CUSTOM",
                ExtraId = "EXT_42",
            };
            RoundTrip(sdr, Endian.Big, skipProps: new[] { "SiteNumberList" });
        }

        // =================================================================
        // WIR – Wafer Information Record
        // =================================================================

        [TestMethod]
        public void Wir_AllFields_RoundTrip()
        {
            var wir = new Wir
            {
                HeadNumber = 1,
                SiteGroup = 1,
                StartTime = new DateTime(2024, 3, 1, 9, 0, 0),
                WaferId = "WAFER_25",
            };
            RoundTrip(wir, Endian.Big);
        }

        [TestMethod]
        public void Wir_Minimal_RoundTrip()
        {
            var wir = new Wir { HeadNumber = 1 };
            RoundTrip(wir, Endian.Big);
        }

        // =================================================================
        // WRR – Wafer Results Record
        // =================================================================

        [TestMethod]
        public void Wrr_AllFields_RoundTrip()
        {
            var wrr = new Wrr
            {
                HeadNumber = 1,
                SiteGroup = 1,
                FinishTime = new DateTime(2024, 3, 1, 17, 30, 0),
                PartCount = 2000,
                RetestCount = 20,
                AbortCount = 3,
                GoodCount = 1800,
                FunctionalCount = 1750,
                WaferId = "WAFER_25",
                FabWaferId = "FAB_W25",
                FrameId = "FRM_01",
                MaskId = "MSK_A",
                UserDescription = "Wafer completed",
                ExecDescription = "Normal completion",
            };
            RoundTrip(wrr, Endian.Big);
            RoundTrip(wrr, Endian.Little);
        }

        // =================================================================
        // WCR – Wafer Configuration Record
        // =================================================================

        [TestMethod]
        public void Wcr_AllFields_RoundTrip()
        {
            var wcr = new Wcr
            {
                WaferSize = 300.0f,
                DieHeight = 5.5f,
                DieWidth = 7.2f,
                Units = 3, // mm
                Flat = "U",
                CenterX = 10,
                CenterY = -5,
                PositiveX = "R",
                PositiveY = "U",
            };
            RoundTrip(wcr, Endian.Big);
            RoundTrip(wcr, Endian.Little);
        }

        // =================================================================
        // PIR – Part Information Record
        // =================================================================

        [TestMethod]
        public void Pir_AllFields_RoundTrip()
        {
            var pir = new Pir
            {
                HeadNumber = 1,
                SiteNumber = 3,
            };
            RoundTrip(pir, Endian.Big);
        }

        // =================================================================
        // PRR – Part Results Record
        // =================================================================

        [TestMethod]
        public void Prr_AllFields_RoundTrip()
        {
            var prr = new Prr
            {
                HeadNumber = 1,
                SiteNumber = 1,
                PartFlag = 0x08, // bit 3 = failed
                TestCount = 150,
                HardBin = 5,
                SoftBin = 12,
                XCoordinate = 42,
                YCoordinate = -17,
                TestTime = 3500,
                PartId = "DIE_042_-017",
                PartText = "Sample part",
                PartFix = new byte[] { 0xAA, 0xBB, 0xCC },
            };
            RoundTrip(prr, Endian.Big);
            RoundTrip(prr, Endian.Little);
        }

        [TestMethod]
        public void Prr_Minimal_RoundTrip()
        {
            var prr = new Prr
            {
                HeadNumber = 1,
                SiteNumber = 1,
                PartFlag = 0x00,
                TestCount = 1,
                HardBin = 1,
            };
            RoundTrip(prr, Endian.Big);
        }

        // =================================================================
        // TSR – Test Synopsis Record
        // =================================================================

        [TestMethod]
        public void Tsr_AllFields_RoundTrip()
        {
            var tsr = new Tsr
            {
                HeadNumber = 1,
                SiteNumber = 1,
                TestType = "P",
                TestNumber = 1001,
                ExecutedCount = 5000,
                FailedCount = 50,
                AlarmCount = 2,
                TestName = "Vcore_Leakage",
                SequencerName = "MainSeq",
                TestLabel = "LKG_001",
                OptionalFlags = 0x00, // all flagged fields present
                TestTime = 0.5f,
                TestMin = 0.001f,
                TestMax = 1.234f,
                TestSum = 2500.0f,
                TestSumOfSquares = 47.001f,
            };
            RoundTrip(tsr, Endian.Big, skipProps: new List<string> { "OptionalFlags" });
        }

        [TestMethod]
        public void Tsr_FlaggedFieldsMissing_RoundTrip()
        {
            var tsr = new Tsr
            {
                HeadNumber = 1,
                SiteNumber = 1,
                TestType = "F",
                TestNumber = 2002,
                ExecutedCount = 100,
                FailedCount = 0,
                TestName = "ScanChain",
                // OptionalFlags not set -> flagged fields absent
            };
            RoundTrip(tsr, Endian.Big);
        }

        // =================================================================
        // PTR – Parametric Test Record
        // =================================================================

        [TestMethod]
        public void Ptr_AllFields_RoundTrip()
        {
            var ptr = new Ptr
            {
                HeadNumber = 1,
                SiteNumber = 3,
                TestNumber = 42,
                TestFlags = 0x00,
                ParametricFlags = 0x00,
                Result = 3.14f,
                TestText = "Vcore",
                AlarmId = "ALARM1",
                OptionalFlags = 0x00,
                ResultScalingExponent = -3,
                LowLimitScalingExponent = -3,
                HighLimitScalingExponent = -3,
                LowLimit = 0.5f,
                HighLimit = 1.5f,
                Units = "mV",
                ResultFormatString = "%7.3f",
                LowLimitFormatString = "%7.3f",
                HighLimitFormatString = "%7.3f",
                LowSpecLimit = 0.1f,
                HighSpecLimit = 2.0f,
            };
            RoundTrip(ptr, Endian.Big);
            RoundTrip(ptr, Endian.Little);
        }

        [TestMethod]
        public void Ptr_FlaggedFieldsMissing_RoundTrip()
        {
            var ptr = new Ptr
            {
                HeadNumber = 1,
                SiteNumber = 1,
                TestFlags = 0x40,
                ParametricFlags = 0x00,
                Result = 1.23f,
                TestText = "Idd",
                OptionalFlags = 0xFF,
            };
            RoundTrip(ptr, Endian.Big);
        }

        // =================================================================
        // MPR – Multiple-Result Parametric Record
        // =================================================================

        [TestMethod]
        public void Mpr_AllFields_RoundTrip()
        {
            var mpr = new Mpr
            {
                HeadNumber = 1,
                SiteNumber = 2,
                TestNumber = 100,
                TestFlags = 0x00,
                ParametricFlags = 0x00,
                PinStates = new byte[] { 0, 1, 2, 3 },
                Results = new float[] { 1.1f, 2.2f, 3.3f, 4.4f },
                TestText = "MultiResult",
                AlarmId = "MPR_ALARM",
                OptionalFlags = 0x00,
                ResultScalingExponent = -6,
                LowLimitScalingExponent = -6,
                HighLimitScalingExponent = -6,
                LowLimit = 0.001f,
                HighLimit = 9.999f,
                StartingCondition = 0.0f,
                ConditionIncrement = 0.5f,
                PinIndexes = new ushort[] { 10, 20, 30, 40 },
                Units = "uA",
                IncrementUnits = "V",
                ResultFormatString = "%9.6f",
                LowLimitFormatString = "%9.6f",
                HighLimitFormatString = "%9.6f",
                LowSpecLimit = 0.0f,
                HighSpecLimit = 10.0f,
            };
            RoundTrip(mpr, Endian.Big, skipProps: new List<string> { "PinStateList" });
            RoundTrip(mpr, Endian.Little, skipProps: new List<string> { "PinStateList" });
        }

        // =================================================================
        // FTR – Functional Test Record
        // =================================================================

        [TestMethod]
        public void Ftr_AllFields_RoundTrip()
        {
            var ftr = new Ftr
            {
                HeadNumber = 1,
                SiteNumber = 1,
                TestNumber = 999,
                TestFlags = 0x00,
                OptionalFlags = 0x00,
                CycleCount = 1000,
                RelativeVectorAddress = 42,
                RepeatCount = 5,
                FailingPinCount = 2,
                XFailureAddress = 100,
                YFailureAddress = 200,
                VectorOffset = 10,
                ReturnIndexes = new ushort[] { 1, 2, 3 },
                ReturnStates = new byte[] { 0, 1, 0 },
                ProgrammedIndexes = new ushort[] { 4, 5 },
                ProgrammedStates = new byte[] { 1, 1 },
                VectorName = "scan_chain_1",
                TimeSet = "TS_FAST",
                OpCode = "NOP",
                TestText = "ScanTest",
                AlarmId = "FTR_ALARM",
                ProgrammedText = "pattern.pat",
                ResultText = "PASS",
                PatternGeneratorNumber = 1,
            };
            RoundTrip(ftr, Endian.Big, skipProps: new List<string> { "ReturnStatesList", "ProgrammedStatesList" });
        }

        [TestMethod]
        public void Ftr_FlaggedFieldsMissing_RoundTrip()
        {
            var ftr = new Ftr
            {
                HeadNumber = 1,
                SiteNumber = 1,
                TestNumber = 500,
                TestFlags = 0x80, // bit 7 = failed
                OptionalFlags = 0xFF, // all flag bits set = flagged fields invalid
            };
            RoundTrip(ftr, Endian.Big, skipProps: new List<string> { "ReturnStatesList", "ProgrammedStatesList" });
        }

        // =================================================================
        // BPS – Begin Program Section
        // =================================================================

        [TestMethod]
        public void Bps_AllFields_RoundTrip()
        {
            var bps = new Bps { Name = "MainSequencer" };
            RoundTrip(bps, Endian.Big);
        }

        [TestMethod]
        public void Bps_Empty_RoundTrip()
        {
            RoundTrip(new Bps(), Endian.Big);
        }

        // =================================================================
        // EPS – End Program Section (marker record, no fields)
        // =================================================================

        [TestMethod]
        public void Eps_RoundTrip()
        {
            RoundTrip(new Eps(), Endian.Big);
        }

        // =================================================================
        // GDR – Generic Data Record (hand-written converter)
        // =================================================================

        [TestMethod]
        public void Gdr_Empty_RoundTrip()
        {
            RoundTrip(new Gdr(), Endian.Big);
        }

        // =================================================================
        // DTR – Datalog Text Record
        // =================================================================

        [TestMethod]
        public void Dtr_AllFields_RoundTrip()
        {
            var dtr = new Dtr { Text = "This is a datalog entry with special chars: <>&\"'" };
            RoundTrip(dtr, Endian.Big);
        }

        [TestMethod]
        public void Dtr_Empty_RoundTrip()
        {
            RoundTrip(new Dtr(), Endian.Big);
        }

        // =================================================================
        // VUR – Version Update Record (hand-written converter)
        // =================================================================

        [TestMethod]
        public void Vur_Standard_RoundTrip()
        {
            var vur = new Vur { UpdateVersionName = new[] { "V4-2007" } };
            RoundTrip(vur, Endian.Big);
        }

        [TestMethod]
        public void Vur_MultipleVersions_RoundTrip()
        {
            var vur = new Vur { UpdateVersionName = new[] { "V4-2007", "V4-2007.1" } };
            RoundTrip(vur, Endian.Big);
        }

        [TestMethod]
        public void Vur_Empty_RoundTrip()
        {
            RoundTrip(new Vur(), Endian.Big);
        }

        // =================================================================
        // PSR – Pattern Sequence Record (V4-2007, flagged arrays)
        // =================================================================

        [TestMethod]
        public void Psr_AllFlaggedArraysPresent_RoundTrip()
        {
            var psr = new Psr
            {
                ContinuationFlag = 0,
                PsrRecordIndex = 1,
                PsrName = "StuckAt",
                OptionalFlags = 0x00,
                TotalPatternFileCount = 2,
                PatternBegin = new ulong[] { 0, 100 },
                PatternEnd = new ulong[] { 99, 199 },
                PatternFileNames = new[] { "pat1.stil", "pat2.stil" },
                PatternLabels = new[] { "P1", "P2" },
                FileIdentifierCodes = new[] { "UID1", "UID2" },
                AtpgInformation = new[] { "ATPG_Tool_v1", "ATPG_Tool_v1" },
                PatternInSrcFileIds = new[] { "SRC1", "SRC2" },
            };
            RoundTrip(psr, Endian.Big);
        }

        [TestMethod]
        public void Psr_FlaggedArraysAbsent_RoundTrip()
        {
            var psr = new Psr
            {
                ContinuationFlag = 0,
                PsrRecordIndex = 2,
                PsrName = "Minimal",
                OptionalFlags = 0x0F,
                TotalPatternFileCount = 1,
                PatternBegin = new ulong[] { 0 },
                PatternEnd = new ulong[] { 50 },
                PatternFileNames = new[] { "only.stil" },
            };
            RoundTrip(psr, Endian.Big);
        }

        // =================================================================
        // Endian cross-check: simple records in both byte orders
        // =================================================================

        [TestMethod]
        public void AllSimpleRecords_LittleEndian_RoundTrip()
        {
            RoundTrip(new Atr { ModifiedTime = DateTime.Now.TruncateToSeconds(), CommandLine = "test" }, Endian.Little);
            RoundTrip(new Bps { Name = "Seq1" }, Endian.Little);
            RoundTrip(new Dtr { Text = "Hello" }, Endian.Little);
            RoundTrip(new Mrr { FinishTime = DateTime.Now.TruncateToSeconds() }, Endian.Little);
            RoundTrip(new Rdr { RetestBins = new ushort[] { 1, 2 } }, Endian.Little);
        }

        // =================================================================
        // Shared round-trip helper
        // =================================================================

        private void RoundTrip<T>(T record, Endian endian, IEnumerable<string>? skipProps = null) where T : StdfRecord
        {
            using var testStream = new MemoryStream();
            using (var writer = new StdfFileWriter(testStream, endian, debug: true))
            {
                if (typeof(T) != typeof(Far))
                {
                    writer.WriteRecord(new Far
                    {
                        CpuType = endian == Endian.Big ? (byte)1 : (byte)2,
                        StdfVersion = 4,
                    });
                }
                writer.WriteRecord(record);
            }
            testStream.Seek(0, SeekOrigin.Begin);

            using var sm = new TestStreamManager(testStream);
            var file = new StdfFile(sm, true) { ThrowOnFormatError = true };
            var result = file.GetSingleRecord<T>();

            var rt = new RoundTrip();
            rt.TestRecordEquality(record, result, skipProps);
        }
    }
}