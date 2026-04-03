using System;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using LinqToStdf;
using System.IO;
using LinqToStdf.Indexing;
using System.Linq;
using LinqToStdf.Records.V4;
using LinqToStdf.Records;
using System.Reflection;
using System.Collections.Generic;

namespace StdfFileTests
{
    static class HelperExtensions
    {
        public static TRecord GetSingleRecord<TRecord>(this StdfFile file) where TRecord : StdfRecord
        {
            StartOfStreamRecord? sos = null;
            Far? far = null;
            TRecord? recordOfInterest = null;
            EndOfStreamRecord? eos = null;
            foreach (var record in file.GetRecordsEnumerable())
            {
                if (sos is null) sos = (StartOfStreamRecord)record;
                else if (far is null)
                {
                    far = (Far)record;
                    if (typeof(TRecord) == typeof(Far))
                    {
                        recordOfInterest = (TRecord)(object)far;
                    }
                }
                else if (recordOfInterest is null) recordOfInterest = (TRecord)record;
                else if (eos is null) eos = (EndOfStreamRecord)record;
                else
                {
                    Assert.Fail("There were extra records");
                }
            }
            Assert.IsNotNull(sos, "No start of stream");
            Assert.IsNotNull(recordOfInterest, "No record of interest");
            Assert.IsNotNull(eos, "No end of stream");
            //TODO: assert things about sos/eos?
            return recordOfInterest;
        }
        public static DateTime TruncateToSeconds(this DateTime dateTime)
        {
            return dateTime.AddTicks(-(dateTime.Ticks % TimeSpan.TicksPerSecond));
        }
    }



    [TestClass]
    public class RoundTrip
    {
        public void Log(string msg)
        {
            System.Diagnostics.Debug.WriteLine(msg);
        }
        [TestInitialize]
        public void Init()
        {
            //LinqToStdf.RecordConverting.ConverterLog.MessageLogged += Log;
        }

        [TestCleanup]
        public void Cleanup()
        {
           // LinqToStdf.RecordConverting.ConverterLog.MessageLogged -= Log;
        }
       


        [TestMethod]
        public void TestFar()
        {
            var far = new Far();
            TestRoundTripEquality(far);

            far.CpuType = 1;
            TestRoundTripEquality(far);

            far.CpuType = 2;
            TestRoundTripEquality(far, endian: Endian.Little);

            far.CpuType = 1;
            far.StdfVersion = 5;
            TestRoundTripEquality(far);
        }

        [TestMethod]
        public void TestAtr()
        {
            var atr = new Atr();
            TestRoundTripEquality(atr);
            atr.CommandLine = "This is a test";
            TestRoundTripEquality(atr);
            atr.ModifiedTime = DateTime.Now.TruncateToSeconds();
            atr.CommandLine = null;
            TestRoundTripEquality(atr);
            atr.ModifiedTime = null;
            TestRoundTripEquality(atr);
        }

        [TestMethod]
        public void TestMir()
        {
            var mir = new Mir();
            TestRoundTripEquality(mir);
            mir.SupervisorName = "Mark";
            TestRoundTripEquality(mir);
        }

        [TestMethod]
        public void TestMrr()
        {
            var mrr = new Mrr();
            TestRoundTripEquality(mrr);
            mrr.ExecDescription = "Super Cool";
            TestRoundTripEquality(mrr);
        }

        [TestMethod]
        public void TestPcr()
        {
            var pcr = new Pcr
            {
                HeadNumber = 1,
                SiteNumber = 1,
            };
            TestRoundTripEquality(pcr);
            pcr.FunctionalCount = 1;
            TestRoundTripEquality(pcr);
        }

        [TestMethod]
        public void TestHbr()
        {
            var hbr = new Hbr
            {
                HeadNumber = 1,
                SiteNumber = 1,
            };
            TestRoundTripEquality(hbr);
            hbr.BinName = "Fred";
            TestRoundTripEquality(hbr);
        }

        [TestMethod]
        public void TestSbr()
        {
            var sbr = new Sbr
            {
                HeadNumber = 1,
                SiteNumber = 1,
            };
            TestRoundTripEquality(sbr);
            sbr.BinName = "Bob";
            TestRoundTripEquality(sbr);
        }

        [TestMethod]
        public void TestPmr()
        {
            var pmr = new Pmr
            {
                HeadNumber = 1,
                SiteNumber = 1,
            };
            TestRoundTripEquality(pmr);
            pmr.SiteNumber = 0;
            TestRoundTripEquality(pmr);
        }

        [TestMethod]
        public void TestPgr()
        {
            var pgr = new Pgr();
            TestRoundTripEquality(pgr);
            pgr.PinIndexes = new ushort[] { 0, 1 };
            TestRoundTripEquality(pgr);
        }
        [TestMethod]
        public void TestPsr()
        {
            var psr = new Psr();
            psr.OptionalFlags = 0x00;
            TestRoundTripEquality(psr);

            psr.PsrName = "meow";
            TestRoundTripEquality(psr);
        }
        [TestMethod]
        public void TestPlr()
        {
            var plr = new Plr
            {
                GroupIndexes = new ushort[] { 0 }
            };
            TestRoundTripEquality(plr);
        }

        [TestMethod]
        public void TestRdr()
        {
            var rdr = new Rdr();
            TestRoundTripEquality(rdr);
            rdr.RetestBins = new ushort[] { 1, 2, 3, 4 };
            TestRoundTripEquality(rdr);
        }

        [TestMethod]
        public void TestSdr()
        {
            var sdr = new Sdr
            {
                HeadNumber = 1,
            };
            TestRoundTripEquality(sdr, skipProps: new[] { "SiteNumberList" });
            sdr.ExtraId = "Professor Snape";
            TestRoundTripEquality(sdr, skipProps: new[] { "SiteNumberList" });
        }

        [TestMethod]
        public void TestWir()
        {
            var wir = new Wir
            {
                HeadNumber = 1,
            };
            TestRoundTripEquality(wir);
            wir.WaferId = "Wolverine";
            TestRoundTripEquality(wir);
        }

        [TestMethod]
        public void TestWrr()
        {
            var wrr = new Wrr
            {
                HeadNumber = 1,
            };
            TestRoundTripEquality(wrr);
            wrr.ExecDescription = "It looks good";
            TestRoundTripEquality(wrr);
        }

        [TestMethod]
        public void TestWcr()
        {
            var wcr = new Wcr();
            TestRoundTripEquality(wcr);
            wcr.PositiveY = "U";
            TestRoundTripEquality(wcr);
        }

        [TestMethod]
        public void TestPir()
        {
            var pir = new Pir();
            //we must skip head number since we persist the missing value 1
            TestRoundTripEquality(pir, skipProps: new[] { "HeadNumber" });
            pir.SiteNumber = 1;
            TestRoundTripEquality(pir, skipProps: new[] { "HeadNumber" });
            pir.HeadNumber = 1;
            TestRoundTripEquality(pir);
        }

        [TestMethod]
        public void TestPrr()
        {
            var prr = new Prr
            {
                HeadNumber = 1,
                SiteNumber = 1,
            };
            TestRoundTripEquality(prr);
            prr.PartFix = new byte[] { 1, 2, 3 };
            TestRoundTripEquality(prr);
        }

        [TestMethod]
        public void TestTsr()
        {
            // ── Case 1: Record truncated before OPT_FLAG ─────────────
            // No flagged fields set → record truncates before OPT_FLAG.
            // OptionalFlags stays null on input and output.
            var tsr = new Tsr
            {
                HeadNumber = 1,
                SiteNumber = 1,
            };
            TestRoundTripEquality(tsr);

            // ── Case 2: All flagged fields present ───────────────────
            // OPT_FLAG = 0x00 means every flagged field is valid.
            // Writer ORs in 0 for each present field → output is 0x00.
            tsr.OptionalFlags = 0x00;
            tsr.TestTime = 0.5f;
            tsr.TestMin = 0.001f;
            tsr.TestMax = 1.234f;
            tsr.TestSum = 2500.0f;
            tsr.TestSumOfSquares = 47.001f;
            TestRoundTripEquality(tsr);

            // ── Case 3: Only some flagged fields present ─────────────
            // Set TestSumOfSquares only; leave others null.
            // Writer auto-computes flag bits for the missing ones:
            //   bit 0 (0x01) = TestMin missing
            //   bit 1 (0x02) = TestMax missing
            //   bit 2 (0x04) = TestTime missing
            //   bit 4 (0x10) = TestSum missing
            // Expected OPT_FLAG on output = 0x01|0x02|0x04|0x10 = 0x17
            var tsr2 = new Tsr
            {
                HeadNumber = 1,
                SiteNumber = 1,
                TestSumOfSquares = 47.001f,
            };
            var result2 = RoundTripRecord(tsr2, Endian.Big, debug: true);
            Assert.AreEqual((byte)0x17, result2.OptionalFlags,
                "OPT_FLAG should have bits set for the four missing flagged fields");
            Assert.AreEqual(47.001f, result2.TestSumOfSquares);
            Assert.IsNull(result2.TestTime);
            Assert.IsNull(result2.TestMin);
            Assert.IsNull(result2.TestMax);
            Assert.IsNull(result2.TestSum);

            // ── Case 4: No flagged fields, but OPT_FLAG explicitly set
            // All flag bits set = every flagged field invalid.
            // Writer ORs computed bits (all set) with input (all set) → 0x37.
            var tsr3 = new Tsr
            {
                HeadNumber = 1,
                SiteNumber = 1,
                OptionalFlags = 0x37,
            };
            TestRoundTripEquality(tsr3);
        }

        [TestMethod]
        public void TestPtr()
        {
            var ptr = new Ptr
            {
                HeadNumber = 1,
                SiteNumber = 1,
            };
            TestRoundTripEquality(ptr);
            ptr.TestFlags = 0xff;
            ptr.OptionalFlags = 0xf7;
            ptr.HighSpecLimit = 40.01f;
            TestRoundTripEquality(ptr,Endian.Big, new List<string>() { "Result" });
        }

        [TestMethod]
        public void TestMpr()
        {
            var mpr = new Mpr
            {
                HeadNumber = 1,
                SiteNumber = 1,
            };
            mpr.OptionalFlags = 0xFF;
            TestRoundTripEquality(mpr,Endian.Big,new List<string>() { "PinStateList" });
            mpr.PinIndexes = new ushort[] { 0, 1 };
            mpr.PinStates = new byte[] { 0, 1 };
            mpr.Results = new float[] { 0.0f, 1.1f };
            TestRoundTripEquality(mpr, Endian.Big, new List<string>() { "PinStateList" });
        }

        [TestMethod]
        public void TestFtr()
        {
            var ftr = new Ftr
            {
                HeadNumber = 1,
                SiteNumber = 1,
            };
            TestRoundTripEquality(ftr,Endian.Big, new List<string>() { "ReturnStatesList", "ProgrammedStatesList" });
        }

        [TestMethod]
        public void TestBps()
        {
            var bps = new Bps();
            TestRoundTripEquality(bps);
        }

        [TestMethod]
        public void TestEps()
        {
            var eps = new Eps();
            TestRoundTripEquality(eps);
        }

        [TestMethod]
        public void TestGdr()
        {
            var gdr = new Gdr();
            TestRoundTripEquality(gdr);
        }

        [TestMethod]
        public void TestDtr()
        {
            var dtr = new Dtr();
            TestRoundTripEquality(dtr);
        }

        [TestMethod]
        public void TestVur()
        {
            var vur = new Vur();
            TestRoundTripEquality(vur);

            vur.UpdateVersionName = new string[] { "v1" };
            TestRoundTripEquality(vur);

            //vur.SetIsArrayFlag(true);
            TestRoundTripEquality(vur);

            vur.UpdateVersionName = new string[] { "v1", "v2" };
            TestRoundTripEquality(vur);
        }
        public void TestRoundTripEquality<TRecord>(TRecord record, Endian endian = Endian.Big, IEnumerable<string> skipProps = null) where TRecord : StdfRecord
        {
            TestRecordEquality(record, RoundTripRecord(record, endian, debug: true), skipProps);
        }
        public void TestRecordEquality<TRecord>(TRecord one, TRecord two, IEnumerable<string> skipProps = null) where TRecord : StdfRecord
        {
            var props = from prop in typeof(TRecord).GetProperties(BindingFlags.Public | BindingFlags.Instance)
                        where prop.Name != nameof(StdfRecord.StdfFile)
                            && prop.Name != nameof(StdfRecord.Offset)
                            && !(skipProps?.Contains(prop.Name) ?? false)
                        let del = (Func<TRecord, object>)((r) => prop.GetGetMethod().Invoke(r, new object[0]))
                        let test = (Action)(() =>
                        {
                            //TODO: test arrays
                            if (prop.PropertyType.IsArray)
                            {
                                var listOne = (System.Collections.IList)del(one);
                                var listTwo = (System.Collections.IList)del(two);
                                Assert.AreEqual(listOne?.Count, listTwo?.Count, $"Arrays for {prop.Name} have different length");
                                for (int i = 0; i < (listOne?.Count ?? 0); i++)
                                {
                                    Assert.AreEqual(listOne[i], listTwo[i], $"{prop.Name} index {i} is different");
                                }
                            }
                            else
                            {
                                Assert.AreEqual(del(one), del(two), $"{prop.Name} not equal");
                            }
                        })
                        select test;
            foreach (var t in props) t();
        }


        public TRecord RoundTripRecord<TRecord>(TRecord record, Endian endian, bool debug) where TRecord : StdfRecord
        {
            using (var testStream = new MemoryStream())
            {
                using (var writer = new StdfFileWriter(testStream, endian, debug: true))
                {
                    if (typeof(TRecord) != typeof(Far))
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

                using (var streamManager = new TestStreamManager(testStream))
                {
                    var file = new StdfFile(streamManager, debug) { ThrowOnFormatError = true };
                    return file.GetSingleRecord<TRecord>();
                }
            }
        }
    }

    class TestStreamManager : IStdfStreamManager, IStdfStreamScope
    {
        readonly MemoryStream _TestStream;
        public TestStreamManager(MemoryStream testStream)
        {
            _TestStream = testStream;
        }

        public string Name => "TestStream";

        Stream IStdfStreamScope.Stream => _TestStream;

        public IStdfStreamScope GetScope()
        {
            _TestStream.Seek(0, SeekOrigin.Begin);
            return this;
        }

        void IDisposable.Dispose()
        {
            //nop
        }
    }
}
