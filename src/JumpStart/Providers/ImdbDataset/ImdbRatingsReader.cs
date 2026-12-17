using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using JumpStart.Core.Models;

namespace JumpStart.Providers.ImdbDataset;

/// <summary>
/// Reads IMDb's <c>title.ratings.tsv.gz</c>: a header line, then one tab-separated line per title
/// (<c>tconst</c>, <c>averageRating</c>, <c>numVotes</c>). Anything that does not look like that file throws
/// <see cref="InvalidDataException"/> before the last row, so the store keeps the ratings in use.
/// </summary>
internal sealed class ImdbRatingsReader
{
    /// <summary>The header line the file must start with.</summary>
    public const string Header = "tconst\taverageRating\tnumVotes";

    /// <summary>Upper limit on the uncompressed size (the real file is about 30 MB).</summary>
    public const long MaxUncompressedBytes = 256L * 1024 * 1024;

    /// <summary>Upper limit on the number of lines (the real file has about 1.6 million).</summary>
    public const long MaxLines = 10_000_000;

    private const int MaxLineLength = 128;

    /// <summary>
    /// Initializes a new instance of the <see cref="ImdbRatingsReader"/> class.
    /// </summary>
    /// <param name="minimumRows">The fewest valid rows a complete file can have.</param>
    public ImdbRatingsReader(long minimumRows)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(minimumRows, 1);
        MinimumRows = minimumRows;
    }

    /// <summary>Gets the fewest valid rows a complete file can have.</summary>
    public long MinimumRows { get; }

    /// <summary>Gets the number of valid rows read so far.</summary>
    public long Rows { get; private set; }

    /// <summary>Gets the number of lines skipped because they were not valid.</summary>
    public long SkippedRows { get; private set; }

    /// <summary>
    /// Reads the rows of a compressed ratings file.
    /// </summary>
    /// <param name="compressed">The <c>.tsv.gz</c> content.</param>
    /// <returns>The valid rows, in file order.</returns>
    public IEnumerable<ImdbRatingRow> Read(Stream compressed)
    {
        ArgumentNullException.ThrowIfNull(compressed);
        return ReadIterator(compressed);
    }

    /// <summary>
    /// Parses one data line.
    /// </summary>
    /// <param name="line">The line, without its line break.</param>
    /// <param name="row">The row, when the line is valid.</param>
    /// <returns><c>true</c> if the line is a valid rating.</returns>
    internal static bool TryParse(string line, out ImdbRatingRow row)
    {
        row = default;
        var parts = line.Split('\t');
        if (parts.Length != 3
            || !ExternalIds.IsValidImdb(parts[0])
            || !double.TryParse(parts[1], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var rating)
            || !double.IsFinite(rating) || rating < 0 || rating > 10
            || !long.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out var votes))
        {
            return false;
        }

        row = new ImdbRatingRow(parts[0], rating, votes);
        return true;
    }

    private IEnumerable<ImdbRatingRow> ReadIterator(Stream compressed)
    {
        Rows = 0;
        SkippedRows = 0;

        using var gzip = new GZipStream(compressed, CompressionMode.Decompress, leaveOpen: true);
        using var limited = new LimitedReadStream(gzip, MaxUncompressedBytes);
        using var reader = new StreamReader(limited, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);

        var header = reader.ReadLine();
        if (!string.Equals(header?.TrimEnd('\r'), Header, StringComparison.Ordinal))
        {
            throw new InvalidDataException("The IMDb ratings file does not start with the expected columns, so it was not imported.");
        }

        long lines = 0;
        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            if (++lines > MaxLines)
            {
                throw new InvalidDataException("The IMDb ratings file is much larger than expected, so it was not imported.");
            }

            line = line.TrimEnd('\r');
            if (line.Length == 0)
            {
                continue;
            }

            if (line.Length <= MaxLineLength && TryParse(line, out var row))
            {
                Rows++;
                yield return row;
                continue;
            }

            SkippedRows++;
            if (TooManySkipped())
            {
                throw new InvalidDataException("Too many lines of the IMDb ratings file could not be read, so it was not imported.");
            }
        }

        if (Rows < MinimumRows)
        {
            throw new InvalidDataException(string.Format(
                CultureInfo.InvariantCulture,
                "The IMDb ratings file holds only {0} titles, fewer than expected, so it was not imported.",
                Rows));
        }

        if (SkippedRows * 100 > Rows)
        {
            throw new InvalidDataException("Too many lines of the IMDb ratings file could not be read, so it was not imported.");
        }
    }

    // More than 1 % of the lines read so far, once at least 1,000 lines were skipped.
    private bool TooManySkipped() => SkippedRows >= 1000 && SkippedRows * 100 > Rows;

    /// <summary>
    /// Throws once more than a set number of bytes was read, so a damaged or hostile file cannot fill memory or disk.
    /// </summary>
    private sealed class LimitedReadStream : Stream
    {
        private readonly Stream _inner;
        private readonly long _limit;
        private long _read;

        public LimitedReadStream(Stream inner, long limit)
        {
            _inner = inner;
            _limit = limit;
        }

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => _read;
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count) => Count(_inner.Read(buffer, offset, count));

        public override int Read(Span<byte> buffer) => Count(_inner.Read(buffer));

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _inner.Dispose();
            }

            base.Dispose(disposing);
        }

        private int Count(int read)
        {
            _read += read;
            if (_read > _limit)
            {
                throw new InvalidDataException("The IMDb ratings file is much larger than expected, so it was not imported.");
            }

            return read;
        }
    }
}
