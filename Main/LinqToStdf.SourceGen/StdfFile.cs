// (c) Copyright Mark Miller.
// This source is subject to the Microsoft Public License.
// See http://www.microsoft.com/resources/sharedsource/licensingbasics/sharedsourcelicenses.mspx.
// All other rights reserved.
using System;
using System.Linq;
using System.Collections.Generic;
using System.Text;
using System.IO;
using LinqToStdf.Records;
using LinqToStdf.CompiledQuerySupport;
using System.Diagnostics;
using LinqToStdf.Indexing;
using System.Collections;
using System.Linq.Expressions;
using System.Reflection;
using System.Diagnostics.CodeAnalysis;
using Newtonsoft.Json;
using System.Xml.Serialization;
using System.Xml;
using LinqToStdf.Records.V4;

namespace LinqToStdf
{

    /// <summary>
    /// The delegate type for methods that add filtering capability to an StdfRecord stream.
    /// </summary>
    /// <param name="input"></param>
    /// <returns></returns>
    public delegate IEnumerable<StdfRecord> RecordFilter(IEnumerable<StdfRecord> input);

    /// <summary>
    /// The main instantiation point for using the library.
    /// </summary>
    /// <remarks>
    /// <para>
    /// This is THE starting point for the library.
    /// You construct an StdfFile over a path, and then
    /// you get access to all the records via a basic
    /// IEnumerable pattern, or via some of the Linq-like
    /// extensions to IRecordContext.
    /// </para>
    /// <para>
    /// By default, StdfFile will be preloaded with converters
    /// suitable for parsing STDF V4 files.
    /// </para>
    /// </remarks>
    public sealed partial class StdfFile : IRecordContext
    {
        public string GUID { get; } = Guid.NewGuid().ToString();
        readonly IStdfStreamManager _StreamManager;
        RewindableByteStream? _Stream;
        readonly static internal RecordConverterFactory _V4ConverterFactory = new RecordConverterFactory();
        /// <summary>
        /// Exposes the ConverterFactory in use for parsing.
        /// This allows record un/converters to be registered.
        /// </summary>
        public RecordConverterFactory ConverterFactory { get; }

        Endian _Endian = Endian.Unknown;
        /// <summary>
        /// Exposes the Endianness of the file.  Will be "uknown" until
        /// after parsing has begun.
        /// </summary>
        public Endian Endian { get { return _Endian; } }

        long? _ExpectedLength = null;
        public long? ExpectedLength { get { return _ExpectedLength; } }

        private PmrLookup? _pmrLookup;

        /// <summary>
        /// This allows you to input an index number and get the pmr record out of it.  They are cached so its quick.
        /// </summary>
        public PmrLookup PmrLookup
        {
            get
            {
                return _pmrLookup ??= new PmrLookup(this);
            }
        }

        private bool? _IsMultiDutFlag = null;
        private object _lock = new object();
        public bool IsMultiDut
        {
            get
            {
                if (_IsMultiDutFlag == null)
                    lock (_lock)
                        _IsMultiDutFlag ??= GetRecords().OfExactType<Pir>().Select(o => o.SiteNumber + "-" + o.HeadNumber).Distinct().Count() > 1;
                return _IsMultiDutFlag!.Value;
            }
        }


        RecordFilter _RecordFilter;
        bool _FiltersLocked;
        readonly object _ISLock = new object();
        private IIndexingStrategy? _IndexingStrategy = null;

        public IIndexingStrategy IndexingStrategy
        {
            get
            {
                //TODO: get this locking pattern right
                if (_IndexingStrategy == null)
                    lock (_ISLock)
                        if (_IndexingStrategy == null)
                        {
                            if (Assembly.GetEntryAssembly()!.GetName().Name == "testhost")
                                _IndexingStrategy ??= new SimpleIndexingStrategy();
                            else
                                _IndexingStrategy ??= new V4StructureIndexingStrategy();
                        }
                return _IndexingStrategy;
            }
            set
            {
                //TODO: prevent this from changing
                lock (_ISLock)
                {
                    EnsureFiltersUnlocked();
                    _IndexingStrategy = value;
                }
            }
        }
        //private bool _enableCorruptRecordRecovery;
        ///// <summary>
        ///// When enabled, the parser attempts byte-by-byte recovery after a
        ///// record converter throws an exception.  It rewinds to the start of
        ///// the failed record, advances one byte at a time, and tries to read
        ///// a new record at each position until a valid record is found or
        ///// <see cref="MaxRecoverySearchBytes"/> bytes have been scanned.
        ///// <para>
        ///// <b>False-positive guard:</b> if two consecutive records fail
        ///// conversion, the parser assumes the first recovery was a false
        ///// positive and terminates with a <see cref="FormatErrorRecord"/>.
        ///// </para>
        ///// When disabled (default), converter exceptions propagate unchanged.
        ///// Defaults to <c>false</c>.  Can only be set before parsing begins.
        ///// </summary>
        //public bool EnableCorruptRecordRecovery
        //{
        //    get => _enableCorruptRecordRecovery;
        //    set { EnsureFiltersUnlocked(); _enableCorruptRecordRecovery = value; }
        //}

        //private int _maxRecoverySearchBytes = 4096;
        ///// <summary>
        ///// Maximum number of bytes to scan forward when attempting
        ///// corrupt-record recovery.  After scanning this many bytes without
        ///// finding a valid record, the parser emits an error and terminates.
        ///// Default: 4096.  Can only be set before parsing begins.
        ///// </summary>
        //public int MaxRecoverySearchBytes
        //{
        //    get => _maxRecoverySearchBytes;
        //    set { EnsureFiltersUnlocked(); _maxRecoverySearchBytes = value; }
        //}
        private bool _ThrowOnFormatError = true;
        /// <summary>
        /// Indicates whether the library should throw in the case of
        /// a format error. (default=true)
        /// This can only be set before parsing has begun.
        /// </summary>
        /// <remarks>
        /// <para>
        /// This allows both tolerant and strict applications
        /// to be written using the same library.
        /// </para>
        /// <para>
        /// If set to false, a <see cref="Records.FormatErrorRecord"/> will be
        /// pushed through the stream instead of throwing an exception,
        /// and if possible, parsing will continue.
        /// However, at this time, most format exceptions are unrecoverable.
        /// In the future, the parser might be more intelligent in the way it
        /// handles issues.
        /// </para>
        /// </remarks>
        public bool ThrowOnFormatError
        {
            get { return _ThrowOnFormatError; }
            set { EnsureFiltersUnlocked(); _ThrowOnFormatError = value; }
        }

        private void EnsureFiltersUnlocked()
        {
            if (_FiltersLocked) throw new InvalidOperationException(Resources.ErrorFiltersLocked);
        }

        /// <summary>
        /// Static constructor that will prepare a converter factory
        /// suitable for parsing STDF V4 records.
        /// </summary>
        static StdfFile()
        {
            StdfV4Specification.RegisterRecords(_V4ConverterFactory);
        }

        /// <summary>
        /// Constructs an StdfFile for the given path, suitable
        /// for parsing STDF V4 files.
        /// </summary>
        /// <param name="path">The path the the STDF file</param>
        public StdfFile(string path) : this(new DefaultFileStreamManager(path), false) { }

        /// <summary>
        /// Constructs an StdfFile for the given path, suitable
        /// for parsing STDF V4 files.
        /// </summary>
        /// <param name="path">The path the the STDF file</param>
        /// <param name="debug">True if you want the converter factory
        /// to emit to a dynamic assembly suitable for debugging IL generation.</param>
        public StdfFile(string path, bool debug) : this(new DefaultFileStreamManager(path), debug) { }

        /// <summary>
        /// Constructs an StdfFile for the given path, suitable
        /// for parsing STDF V4 files.
        /// </summary>
        /// <param name="path">The path the the STDF file</param>
        /// <param name="strat">Strategy inputted. Set it to the V4StructureIndexingStrategy as it 
        ///                     can provide a 350x performance bump in certain scenarios.</param>
        public StdfFile(string path, IIndexingStrategy strat, bool debug = false) : this(new DefaultFileStreamManager(path), debug)
        {
            IndexingStrategy = strat;
        }

        /// <summary>
        /// Constructs an StdfFile for the given path, suitable
        /// for parsing STDF V4 files.
        /// </summary>
        /// <param name="streamManager">The STDF stream manager to use</param>
        public StdfFile(IStdfStreamManager streamManager) : this(streamManager, false) { }

        /// <summary>
        /// Constructs an StdfFile for the given path, suitable
        /// for parsing STDF V4 files.
        /// </summary>
        /// <param name="streamManager">The STDF stream manager to use</param>
        /// <param name="debug">True if you want the converter factory
        /// to emit to a dynamic assembly suitable for debugging IL generation.</param>
        public StdfFile(IStdfStreamManager streamManager, bool debug) : this(streamManager, debug, null) { }

        bool NoStdf = false;
        public StdfFile(CachingIndexingStrategy strat) : this(null,false,null)
        {
            NoStdf = true;
            IndexingStrategy = strat;
        }
        static RecordConverterFactory CreateConverterFactory(bool debug, RecordsAndFields? recordsAndFields)
        {
            if (debug || recordsAndFields != null)
            {
                var factory = new RecordConverterFactory(recordsAndFields) { Debug = debug };
                StdfV4Specification.RegisterRecords(factory);
                return factory;
            }
            else
            {
                return new RecordConverterFactory(_V4ConverterFactory);
            }
        }
        internal StdfFile(IStdfStreamManager streamManager, bool debug, RecordsAndFields? recordsAndFields)
            : this(streamManager, CreateConverterFactory(debug, recordsAndFields))
        {
        }

        internal StdfFile(IStdfStreamManager streamManager, RecordConverterFactory recordConverterFactory)
        {
            _StreamManager = streamManager;
            _RecordFilter = BuiltInFilters.IdentityFilter;
            ConverterFactory = recordConverterFactory;
        }

        /// <summary>
        /// Adds a record filter to the stream.
        /// Note, if caching is enabled, filters will only be run on the
        /// first time through the file.  If filtering needs to occur
        /// all the time, turn off caching, or apply the filter to the results
        /// of the call to <see cref="GetRecords"/>.
        /// </summary>
        public void AddFilter(RecordFilter filter)
        {
            EnsureFiltersUnlocked();
            _RecordFilter = _RecordFilter.Chain(filter);
        }

        IEnumerable<StdfRecord> SetStdfFile(IEnumerable<StdfRecord> records)
        {
            foreach (var r in records)
            {
                r.StdfFile = this;
                yield return r;
            }
        }

        private RecordFilter GetBaseRecordFilter()
        {
            RecordFilter filter = SetStdfFile;
            return _ThrowOnFormatError ? filter.Chain(BuiltInFilters.ThrowOnFormatError) : filter;
        }

        private RecordFilter GetTopRecordFilter()
        {
            return IndexingStrategy.CacheRecords;
        }

        public IQueryable<StdfRecord> GetRecords()
        {
            return new Queryable<StdfRecord>(GetRecordsEnumerable(), IndexingStrategy.TransformQuery);
        }

        internal abstract class Queryable
        {

            internal static IQueryable Create(Type elementType, IEnumerable sequence, Func<Expression, Expression> transform)
            {
                return (IQueryable)(Activator.CreateInstance(typeof(Queryable<>).MakeGenericType(new Type[] { elementType }), BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance, null, new object[] { sequence, transform }, null) ?? throw new InvalidOperationException("Couldn't create Queryable instance."));
            }

            internal static IQueryable Create(Type elementType, Expression expression, Func<Expression, Expression> transform)
            {
                return (IQueryable)(Activator.CreateInstance(typeof(Queryable<>).MakeGenericType(new Type[] { elementType }), BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance, null, new object[] { expression, transform }, null) ?? throw new InvalidOperationException("Couldn't create Queryable instance."));
            }

            public abstract IEnumerable Enumerable { get; }
            public abstract Expression Expression { get; }
        }

        internal class Queryable<T> : Queryable, IOrderedQueryable<T>, IQueryProvider
        {
            EnumerableQuery<T>? _EnumerableQuery;
            readonly Func<Expression, Expression> _ExpressionTransform;
            readonly Expression _Expression;

            Queryable(Func<Expression, Expression> expressionTransform)
            {
                _ExpressionTransform = expressionTransform;
                //we need _Expression to be "assigned" before exiting this ctor to make nullability analysis happy, but we can't assign it
                //because we need to access "this". So, assign a dummy, non-null value and overwrite it.
                _Expression = Expression.Constant(null);
            }

            public Queryable(IEnumerable<T> enumerable, Func<Expression, Expression> expressionTransform)
                : this(expressionTransform)
            {
                _EnumerableQuery = new EnumerableQuery<T>(enumerable);
                _Expression = Expression.Constant(this);
            }

            public Queryable(Expression expression, Func<Expression, Expression> expressionTransform)
                : this(expressionTransform)
            {
                _Expression = expression;
            }

            [MemberNotNull(nameof(_EnumerableQuery))]
            void EnsureEnumerableQuery()
            {
                _EnumerableQuery ??= new EnumerableQuery<T>(new QueryableRewriter().Visit(_ExpressionTransform(_Expression)));
            }

            private IEnumerator<T> GetEnumeratorInternal()
            {
                EnsureEnumerableQuery();
                return ((IEnumerable<T>)this._EnumerableQuery).GetEnumerator();
            }

            #region IEnumerable<T> Members

            public IEnumerator<T> GetEnumerator()
            {
                return GetEnumeratorInternal();
            }

            #endregion

            #region IEnumerable Members

            System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator()
            {
                return GetEnumeratorInternal();
            }

            #endregion

            #region IQueryable Members

            public Type ElementType
            {
                get { return typeof(T); }
            }

            public override Expression Expression
            {
                get { return _Expression; }
            }

            public override IEnumerable Enumerable
            {
                get
                {
                    EnsureEnumerableQuery();
                    return _EnumerableQuery;
                }
            }

            public IQueryProvider Provider
            {
                get { return this; }
            }

            #endregion

            #region IQueryProvider Members

            public IQueryable<TElement> CreateQuery<TElement>(Expression expression)
            {
                return new Queryable<TElement>(expression, _ExpressionTransform);
            }

            public IQueryable CreateQuery(Expression expression)
            {
                var type = TypeHelper.FindGenericType(typeof(IQueryable<>), expression.Type);
                if (type is null)
                {
                    throw new ArgumentException("Could not find type", "expression");
                }
                return Queryable.Create(type.GetGenericArguments()[0], expression, _ExpressionTransform);
            }

            public TResult Execute<TResult>(Expression expression)
            {
                var queryable = _EnumerableQuery ?? new EnumerableQuery<T>(_Expression);
                return ((IQueryProvider)queryable).Execute<TResult>(new QueryableRewriter().Visit(_ExpressionTransform(expression)));
            }

            public object Execute(Expression expression)
            {
                var queryable = _EnumerableQuery ?? new EnumerableQuery<T>(_Expression);
                return ((IQueryProvider)queryable).Execute(new QueryableRewriter().Visit(_ExpressionTransform(expression))) ?? throw new InvalidOperationException("Execute returned null");
            }

            #endregion

            class QueryableRewriter : ExpressionVisitor
            {
                protected override Expression VisitConstant(ConstantExpression node)
                {
                    if (!(node.Value is Queryable queryable))
                    {
                        return base.VisitConstant(node);
                    }
                    if (queryable.Enumerable != null)
                    {
                        //TODO: get public type?
                        return base.VisitConstant(Expression.Constant(queryable.Enumerable));
                    }
                    return Visit(queryable.Expression);
                }
            }
        }

        /// <summary>
        /// Gets all the records in the file as a lazy <see cref="IEnumerable{StdfRecord}"/> stream.
        /// </summary>
        /// <remarks>
        /// <para>
        /// The nested foreach loops build a <b>linear filter pipeline</b> read inside-out:
        /// <code>
        /// Source → BaseFilter → UserFilter → TopFilter → caller
        ///
        /// var raw   = InternalGetAllRecords();        // 1. reads bytes, converts to StdfRecord objects
        /// var baseF = GetBaseRecordFilter()(raw);     // 2. sets r.StdfFile = this; optionally chains ThrowOnFormatError
        /// var userF = _RecordFilter(baseF);           // 3. any filters added via AddFilter() (default = pass-through)
        /// var topF  = GetTopRecordFilter()(userF);    // 4. IndexingStrategy.CacheRecords (caching / indexing layer)
        /// foreach (var record in topF) yield return;  // 5. lazy — records flow one at a time
        /// </code>
        /// Each filter is a <see cref="RecordFilter"/> delegate
        /// (<c>IEnumerable&lt;StdfRecord&gt; → IEnumerable&lt;StdfRecord&gt;</c>)
        /// composed via <c>.Chain()</c> (like middleware).
        /// </para>
        /// <para>
        /// <b>NoStdf branch:</b> same pipeline, but the source is pre-cached records
        /// from a <see cref="CachingIndexingStrategy"/> instead of a file on disk.
        /// </para>
        /// <para>
        /// <b>Normal (else) branch:</b> also captures <c>FileName</c>, <c>Endian</c>,
        /// and <c>ExpectedLength</c> from the <see cref="StartOfStreamRecord"/> as bookkeeping.
        /// </para>
        /// <para>
        /// The method uses <c>yield return</c> so it is fully lazy — critical for 10 GB+ files.
        /// </para>
        /// </remarks>
        public IEnumerable<StdfRecord> GetRecordsEnumerable()
        {
            _FiltersLocked = true;
            if (NoStdf)
            {
                CachingIndexingStrategy strat = IndexingStrategy as CachingIndexingStrategy;
                foreach (var record in GetTopRecordFilter()(_RecordFilter(GetBaseRecordFilter()(strat.EnumerateIndexedRecords()))))
                {
                    yield return record;
                }
            }
            else
            {
                foreach (var record in GetTopRecordFilter()(_RecordFilter(GetBaseRecordFilter()(InternalGetAllRecords()))))
                {
                    if (record.GetType() == typeof(StartOfStreamRecord))
                    {
                        var sosRecord = (StartOfStreamRecord)record;
                        sosRecord.FileName = _StreamManager.Name;
                        if (_Endian == Endian.Unknown)
                        {
                            _Endian = sosRecord.Endian;
                        }
                        _ExpectedLength = sosRecord.ExpectedLength;
                    }
                    yield return record;
                }
            }
        }

        /// <summary>
        /// Consumes all the records in the StdfFile
        /// </summary>
        /// <remarks>
        /// This is useful if you have a set of filters set up, but no need for iterating
        /// through the records themselves at the end of the chain.
        /// </remarks>
        /// <returns>The count of records consumed at the end of the chain.</returns>
        public int Consume()
        {
            return this.GetRecords().Count();
        }

        #region Rewind and Seek APIs

        void EnterSeekMode()
        {
            _InSeekMode = true;
        }

        /// <summary>
        /// Rewinds the underlying stream to the just after the last record conversion
        /// that yielded a known record and enters "seek" mode, where the stream will 
        /// be assumed corrupt and searched for byte sequences that will identify the
        /// record boundarie. When the record stream is re-aquired, a CorruptDataRecord
        /// will be emitted containing the bytes between the last known good record and
        /// the newly-aquired record stream.
        /// Must be called within the context of live record reading.
        /// </summary>
        public void RewindAndSeek()
        {
            EnterSeekMode();
        }

        SeekAlgorithm _SeekAlgorithm = SeekAlgorithms.Identity;

        /// <summary>
        /// Adds a <see cref="SeekAlgorithm"/> to be used if <see cref="RewindAndSeek()"/> is called.
        /// </summary>
        /// <param name="algorithm"></param>
        public void AddSeekAlgorithm(SeekAlgorithm algorithm)
        {
            _SeekAlgorithm = _SeekAlgorithm.Chain(algorithm);
        }

        #endregion

        //indicates we are in seek mode
        bool _InSeekMode;
        
        IEnumerable<StdfRecord> InternalGetAllRecords()
        {
            //set this in case the last time we ended in seek mode
            _InSeekMode = false;
            using (IStdfStreamScope streamScope = _StreamManager.GetScope())
            {
                try
                {
                    _Stream = new RewindableByteStream(streamScope.Stream);
                    //read the FAR to get endianness
                    var endian = Endian.Little;
                    var far = new byte[6];
                    if (_Stream.Read(far, 6) < 6)
                    {
                        yield return new StartOfStreamRecord { Endian = Endian.Unknown, ExpectedLength = _Stream.Length };
                        yield return new FormatErrorRecord
                        {
                            Message = Resources.FarReadError,
                            Recoverable = false
                        };
                        yield return new EndOfStreamRecord();
                        yield break;
                    }
                    endian = far[4] < 2 ? Endian.Big : Endian.Little;
                    var stdfVersion = far[5];
                    var length = (endian == Endian.Little ? far[0] : far[1]);
                    if (length != 2)
                    {
                        yield return new StartOfStreamRecord { Endian = endian, ExpectedLength = _Stream.Length };
                        yield return new FormatErrorRecord
                        {
                            Message = Resources.FarLengthError,
                            Recoverable = false
                        };
                        yield return new EndOfStreamRecord { Offset = 2 };
                        yield break;
                    }
                    //validate record type
                    if (far[2] != 0)
                    {
                        yield return new StartOfStreamRecord { Endian = endian, ExpectedLength = _Stream.Length };
                        yield return new FormatErrorRecord
                        {
                            Offset = 2,
                            Message = Resources.FarRecordTypeError,
                            Recoverable = false
                        };
                        yield return new EndOfStreamRecord { Offset = 6 };
                        yield break;
                    }
                    //validate record type
                    if (far[3] != 10)
                    {
                        yield return new StartOfStreamRecord { Endian = endian, ExpectedLength = _Stream.Length };
                        yield return new FormatErrorRecord
                        {
                            Offset = 3,
                            Message = Resources.FarRecordSubTypeError,
                            Recoverable = false
                        };
                        yield return new EndOfStreamRecord { Offset = 3 };
                        yield break;
                    }
                    //OK we're satisfied, let's go
                    yield return new StartOfStreamRecord() { Endian = endian, ExpectedLength = _Stream.Length };
                    yield return new LinqToStdf.Records.V4.Far() { CpuType = far[4], StdfVersion = far[5] };

                    //flush the memory
                    _Stream.Flush();

                    //now we have the FAR out of the way, and we can blow through the rest.
                    bool lastRecordWasRecovered = false;
                    while (true)
                    {
                        if (_InSeekMode)
                        {
                            _Stream.RewindAll();
                            int backup = -1;
                            //create the callback algorithms use to indicate the found something
                            void BackupCallback(int bytes) { backup = bytes; }
                            var corruptOffset = _Stream.Offset;
                            //set up the seek algorithms and consume the sequence.
                            var algorithm = _SeekAlgorithm(_Stream.ReadAsByteSequence(), endian, BackupCallback);
                            algorithm.Count();
                            //when we get here, one of the algorithms has found the record stream,
                            //or we went to the end of the stream

                            var recoverable = false;
                            if (backup != -1)
                            {
                                //someone found where we need to be, backup the number of bytes they suggest
                                _Stream.Rewind(backup);
                                recoverable = true;
                            }
                            //spit out the corrupt data
                            yield return new CorruptDataRecord()
                            {
                                CorruptData = _Stream.DumpDataToCurrentOffset(),
                                Offset = corruptOffset,
                                Recoverable = recoverable
                            };
                            //the data's gone out the door, so flush it
                            _Stream.Flush();
                            if (!recoverable)
                            {
                                //we got to the end without finding anything
                                //spit out a format error
                                yield return new FormatErrorRecord()
                                {
                                    Message = Resources.EOFInSeekMode,
                                    Recoverable = false,
                                    Offset = _Stream.Offset
                                };
                                yield return new EndOfStreamRecord() { Offset = _Stream.Offset };
                                yield break;
                            }
                            _InSeekMode = false;
                        }
                        var position = _Stream.Offset;
                        //read a record header
                        RecordHeader? header = _Stream.ReadHeader(endian);
                        //null means we hit EOS
                        if (header == null)
                        {
                            if (!_Stream.PastEndOfStream)
                            {
                                //Something's wrong. We know the offset is rewound
                                //to the begining of the header.  If there's still
                                //data, we're corrupt
                                yield return new CorruptDataRecord()
                                {
                                    Offset = position,
                                    //TODO: leverage the data in the stream.
                                    //we know we've hit the end, so we can just dump
                                    //the remaining memoized data
                                    CorruptData = _Stream.DumpRemainingData(),
                                    Recoverable = false
                                };
                                yield return new FormatErrorRecord()
                                {
                                    Message = Resources.EOFInHeader,
                                    Recoverable = false,
                                    Offset = position
                                };
                            }
                            yield return new EndOfStreamRecord() { Offset = _Stream.Offset };
                            yield break;
                        }
                        var contents = new byte[header.Value.Length];
                        int read = _Stream.Read(contents, contents.Length);

                        // ── Zero-header detection ─────────────────────────
                        // An all-zero header (REC_LEN=0, REC_TYP=0, REC_SUB=0)
                        // indicates a zeroed-out region in the file — a common
                        // corruption pattern from disk errors or aborted writes.
                        // RecordType(0,0) is not a valid STDF record type.
                        if (header.Value.Length == 0
                            && header.Value.RecordType == new RecordType(0, 0))
                        {
                            // Scan forward past the remaining zero bytes
                            var corruptZeros = new List<byte>();
                            while (true)
                            {
                                long peekPos = _Stream.Offset;
                                var nextHeader = _Stream.ReadHeader(endian);
                                if (nextHeader == null) break;

                                if (nextHeader.Value.Length == 0
                                    && nextHeader.Value.RecordType == new RecordType(0, 0))
                                {
                                    // Another zero header — accumulate the 4 header bytes
                                    corruptZeros.AddRange(new byte[4]);
                                    continue;
                                }

                                // Non-zero header found — rewind so the main loop
                                // reads it on the next iteration
                                _Stream.Rewind((int)(_Stream.Offset - peekPos));
                                break;
                            }

                            //if (_enableCorruptRecordRecovery)
                            //{
                            //    yield return new CorruptDataRecord()
                            //    {
                            //        Offset = position,
                            //        CorruptData = new byte[4 + corruptZeros.Count], // first zero header + rest
                            //        Recoverable = true,
                            //    };
                            //    lastRecordWasRecovered = true;
                            //    continue;
                            //}
                            //else
                            //{
                                throw new StdfFormatException(
                                    $"Corrupt zero-filled region detected at offset {position} "
                                    + $"({4 + corruptZeros.Count} zero bytes).");
                            //}
                        }
                        if (read < contents.Length)
                        {
                            //rewind to the beginning of the record (read bytes + the header)
                            _Stream.Rewind((int)(_Stream.Offset - position));
                            yield return new CorruptDataRecord()
                            {
                                Offset = position,
                                CorruptData = _Stream.DumpRemainingData(),
                                Recoverable = false
                            };
                            yield return new FormatErrorRecord()
                            {
                                Message = Resources.EOFInRecordContent,
                                Recoverable = false,
                                Offset = position
                            };
                            yield return new EndOfStreamRecord() { Offset = _Stream.Offset };
                            yield break;
                        }
                        else
                        {
                            var ur = new UnknownRecord(header.Value.RecordType, contents, endian) { Offset = position };
                            StdfRecord? r = null;
                            bool conversionFailed = false;

                            //try
                            //{
                                r = ConverterFactory.Convert(ur);
                            //}
                            //catch (Exception) when (_enableCorruptRecordRecovery)
                            //{
                            //    // Caught only when recovery is enabled.
                            //    // When disabled the exception propagates (original behavior).
                            //    conversionFailed = true;
                            //}

                            // When recovery is enabled, treat an UnknownRecord result
                            // (no registered converter for this RecordType) as a
                            // conversion failure — the "header" was likely read from
                            // corrupt data and the type/subtype are garbage.
                            //if (!conversionFailed && _enableCorruptRecordRecovery
                            //    && r is not null && r.GetType() == typeof(UnknownRecord))
                            //{
                            //    conversionFailed = true;
                            //}

                            //if (conversionFailed)
                            //{
                            //    // False-positive guard
                            //    // If the previous record was recovered via
                            //    // scanning and this one ALSO fails, the earlier
                            //    // recovery was almost certainly a false positive.
                            //    if (lastRecordWasRecovered)
                            //    {
                            //        yield return new FormatErrorRecord()
                            //        {
                            //            Message = "Consecutive record conversion failures after "
                            //                    + "recovery — the previous recovery was likely "
                            //                    + "a false positive.",
                            //            Recoverable = false,
                            //            Offset = position,
                            //        };
                            //        yield return new EndOfStreamRecord() { Offset = position };
                            //        yield break;
                            //    }

                            //    //  Byte-by-byte recovery scan
                            //    // Rewind to the start of the failed record and
                            //    // advance one byte at a time, trying to read a
                            //    // valid record at each offset.
                            //    _Stream.Rewind((int)(_Stream.Offset - position));

                            //    var corruptBytes = new List<byte>();
                            //    bool recovered = false;
                            //    StdfRecord? recoveredRecord = null;

                            //    while (corruptBytes.Count < _maxRecoverySearchBytes)
                            //    {
                            //        // Advance one byte — this byte is corrupt
                            //        var b = new byte[1];
                            //        if (_Stream.Read(b, 1) < 1) break;
                            //        corruptBytes.Add(b[0]);

                            //        long candidatePos = _Stream.Offset;

                            //        // Try to read a record header at this position
                            //        var candidateHeader = _Stream.ReadHeader(endian);
                            //        if (candidateHeader == null) break;

                            //        // Try to read the full record content
                            //        var candidateContent = new byte[candidateHeader.Value.Length];
                            //        if (_Stream.Read(candidateContent, candidateContent.Length)
                            //            < candidateContent.Length)
                            //            break;

                            //        // Try to convert the candidate record
                            //        var candidateUr = new UnknownRecord(
                            //            candidateHeader.Value.RecordType,
                            //            candidateContent, endian)
                            //        { Offset = candidatePos };
                            //        try
                            //        {
                            //            var converted = ConverterFactory.Convert(candidateUr);
                            //            if (converted.GetType() != typeof(UnknownRecord))
                            //            {
                            //                // Found a valid concrete record
                            //                recoveredRecord = converted;
                            //                recoveredRecord.Offset = candidatePos;
                            //                recovered = true;
                            //                _Stream.Flush();
                            //                break;
                            //            }
                            //        }
                            //        catch { /* Not a valid record at this offset */ }

                            //        // Undo header + content reads so the next
                            //        // iteration advances only one byte forward
                            //        _Stream.Rewind((int)(_Stream.Offset - candidatePos));
                            //    }

                            //    if (recovered)
                            //    {
                            //        yield return new CorruptDataRecord()
                            //        {
                            //            Offset = position,
                            //            CorruptData = corruptBytes.ToArray(),
                            //            Recoverable = true,
                            //        };
                            //        lastRecordWasRecovered = true;
                            //        yield return recoveredRecord!;
                            //    }
                            //    else
                            //    {
                            //        // Recovery scan exhausted — terminate
                            //        yield return new CorruptDataRecord()
                            //        {
                            //            Offset = position,
                            //            CorruptData = corruptBytes.ToArray(),
                            //            Recoverable = false,
                            //        };
                            //        yield return new FormatErrorRecord()
                            //        {
                            //            Message = $"Could not recover after scanning "
                            //                    + $"{corruptBytes.Count} bytes from offset {position}.",
                            //            Recoverable = false,
                            //            Offset = position,
                            //        };
                            //        yield return new EndOfStreamRecord() { Offset = _Stream.Offset };
                            //        yield break;
                            //    }
                            //}
                            //else
                            //{
                            //    // Normal successful conversion
                            //    lastRecordWasRecovered = false;
                            //    if (r!.GetType() != typeof(UnknownRecord))
                            //    {
                            //        _Stream.Flush();
                            //    }
                            //    r.Offset = position;
                            //    yield return r;
                            //}

                            // Normal successful conversion
                            lastRecordWasRecovered = false;
                            if (r!.GetType() != typeof(UnknownRecord))
                            {
                                _Stream.Flush();
                            }
                            r.Offset = position;
                            yield return r;
                        }
                    }
                }
                finally
                {
                    //set stream to null so we're not holding onto it
                    _Stream = null;
                }
            }
        }

        #region IRecordContext Members

        /// <summary>
        /// Implementation of <see cref="IRecordContext.StdfFile"/> to enable
        /// the extension methods. (returns this)
        /// </summary>
        StdfFile IRecordContext.StdfFile
        {
            get { return this; }
        }

        #endregion
        #region Converters
        public void ToJSON(string outputLocation)
        {
            JsonSerializer jsonSerializer = new JsonSerializer();
            //jsonSerializer.Converters.Add(new JavaScriptDateTimeConverter());
            jsonSerializer.NullValueHandling = NullValueHandling.Ignore;
            jsonSerializer.Formatting = Newtonsoft.Json.Formatting.Indented;

            using (StreamWriter sw = new StreamWriter(outputLocation))
            using (JsonWriter jsonwriter = new JsonTextWriter(sw))
            {
                jsonwriter.WriteStartArray();
                foreach (var rec in GetRecordsEnumerable())
                {
                    rec.ConvertToJSON(jsonSerializer, jsonwriter);
                }
                jsonwriter.WriteEndArray();
                jsonwriter.Flush();
                jsonwriter.Close();
            }
        }
        public void ToXML(string outputLocation)
        {
            XmlWriterSettings xmlWriterSettings = new XmlWriterSettings() { Indent = true, NamespaceHandling = NamespaceHandling.OmitDuplicates };
            XmlAttributeOverrides xmlAttributeOverrides = new XmlAttributeOverrides();
            using (StreamWriter stream = new StreamWriter(outputLocation))
            using (XmlWriter writer = XmlWriter.Create(stream, xmlWriterSettings))
            {
                writer.WriteStartDocument();
                writer.WriteStartElement("STDF_Main");

                foreach (var rec in GetRecordsEnumerable())
                {
                    rec.ConvertToXML(writer);
                }
                writer.WriteEndElement();// ("STDF_Main");
                writer.WriteEndDocument();
                writer.Flush();
                writer.Close();
                writer.Dispose();
            }
        }
        public void ToSTDF(string outputLocation)
        {
            StdfFileWriter stdfFileWriter = new StdfFileWriter(outputLocation);
            stdfFileWriter.WriteRecords(GetRecordsEnumerable());
            stdfFileWriter.Dispose();
        }

        #endregion Converters

    }
}
