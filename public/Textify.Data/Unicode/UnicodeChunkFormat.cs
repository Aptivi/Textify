//
// Textify  Copyright (C) 2023-2025  Aptivi
//
// This file is part of Textify
//
// Textify is free software: you can redistribute it and/or modify
// it under the terms of the GNU General Public License as published by
// the Free Software Foundation, either version 3 of the License, or
// (at your option) any later version.
//
// Textify is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY, without even the implied warranty of
// MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
// GNU General Public License for more details.
//
// You should have received a copy of the GNU General Public License
// along with this program.  If not, see <https://www.gnu.org/licenses/>.
//

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace Textify.Data.Unicode
{
    /// <summary>
    /// Chunked Unicode data container. This file is shared by the library (Textify) and the
    /// generator tool (Textify.UnicodeChunker), so both sides always agree on the layout.
    /// 
    /// <code>
    /// File:
    ///   [4]  uint32  magic ("TXUC")
    ///   [1]  byte    version
    ///   [4]  int32   chunkCount
    ///   [20] chunkCount x
    ///        {
    ///          [4] int32 firstCp
    ///          [8] int64 offset
    ///          [4] int32 compressedLength
    ///          [4] int32 rawLength
    ///        }
    ///        
    ///   chunk blobs (deflate), at the absolute offsets listed above
    ///
    /// Chunk (after inflating):
    ///   [4] int32   count
    ///   [4] int32   cps[count]            (strictly ascending)
    ///   [4] int32   offsets[count + 1]    (relative to payload start; last = payload length)
    ///   
    ///   payload: UTF-8 XML of each &lt;char&gt; element, back to back
    /// </code>
    /// 
    /// All integers are little-endian.
    /// </summary>
    internal static class UnicodeChunkFormat
    {
        internal const uint Magic = 0x43555854; // 'T' 'X' 'U' 'C'
        internal const byte Version = 1;
        private const int HeaderFixedSize = 4 + 1 + 4;
        private const int IndexEntrySize = 4 + 8 + 4 + 4;

        internal static UnicodeEncodedChunk EncodeChunk(IReadOnlyList<int> cps, IReadOnlyList<byte[]> items)
        {
            if (cps.Count == 0 || cps.Count != items.Count)
                throw new ArgumentException("A chunk needs at least one entry, and cps/items must match.");

            // Encode a chunk for the payload metadata
            byte[] raw;
            using (var rawStream = new MemoryStream())
            {
                using (var writer = new BinaryWriter(rawStream, Encoding.UTF8, leaveOpen: true))
                {
                    // Count of entries
                    writer.Write(cps.Count);
                    foreach (int cp in cps)
                        writer.Write(cp);

                    // Calculate offsets for each entry
                    int offset = 0;
                    foreach (var item in items)
                    {
                        writer.Write(offset);
                        offset += item.Length;
                    }
                    writer.Write(offset);

                    // Write the entry contents itself
                    foreach (var item in items)
                        writer.Write(item);
                }
                raw = rawStream.ToArray();
            }

            // Compress the chunk
            using var compressed = new MemoryStream();
            using (var deflate = new DeflateStream(compressed, CompressionLevel.Optimal, leaveOpen: true))
                deflate.Write(raw, 0, raw.Length);
            return new UnicodeEncodedChunk()
            {
                FirstCp = cps[0],
                Data = compressed.ToArray(),
                RawLength = raw.Length,
            };
        }

        internal static void WriteFile(Stream output, IReadOnlyList<UnicodeEncodedChunk> chunks)
        {
            // Write the magic number and the chunks count
            using var writer = new BinaryWriter(output, Encoding.UTF8, leaveOpen: true);
            writer.Write(Magic);
            writer.Write(Version);
            writer.Write(chunks.Count);

            // Populate information for each chunk
            long offset = HeaderFixedSize + (long)chunks.Count * IndexEntrySize;
            foreach (var chunk in chunks)
            {
                writer.Write(chunk.FirstCp);
                writer.Write(offset);
                writer.Write(chunk.Data.Length);
                writer.Write(chunk.RawLength);
                offset += chunk.Data.Length;
            }

            // Write chunk data
            foreach (var chunk in chunks)
                writer.Write(chunk.Data);
        }

        internal static UnicodeChunkRef[] ReadIndex(Stream input)
        {
            using var reader = new BinaryReader(input, Encoding.UTF8, leaveOpen: true);
            if (reader.ReadUInt32() != Magic)
                throw new InvalidDataException("Not a Textify Unicode chunk file.");
            byte version = reader.ReadByte();
            if (version != Version)
                throw new InvalidDataException($"Unsupported chunk file version {version}.");
            int count = reader.ReadInt32();
            if (count < 0 || count > 0x110000)
                throw new InvalidDataException("Corrupt chunk table.");

            // Build new Unicode chunk references
            var index = new UnicodeChunkRef[count];
            for (int i = 0; i < count; i++)
            {
                index[i] = new UnicodeChunkRef(reader.ReadInt32(), reader.ReadInt64(), reader.ReadInt32(), reader.ReadInt32());
                if (i > 0 && index[i].FirstCp <= index[i - 1].FirstCp)
                    throw new InvalidDataException("Chunk table is not sorted.");
            }
            return index;
        }

        /// <summary>
        /// Finds the chunk that would contain <paramref name="cp"/>: the last one whose first code point is &lt;= cp.
        /// </summary>
        internal static int FindChunk(UnicodeChunkRef[] index, int cp)
        {
            int lo = 0, hi = index.Length - 1, found = -1;
            while (lo <= hi)
            {
                int mid = lo + ((hi - lo) >> 1);
                if (index[mid].FirstCp <= cp)
                {
                    found = mid;
                    lo = mid + 1;
                }
                else
                    hi = mid - 1;
            }
            return found;
        }

        internal static byte[] DecodeChunk(byte[] compressed, int rawLength)
        {
            // Open the deflate stream to decompress the chunk.
            var raw = new byte[rawLength];
            using var input = new MemoryStream(compressed, writable: false);
            using var deflate = new DeflateStream(input, CompressionMode.Decompress);

            // Read the chunk and return the decoded chunk.
            int read = 0;
            while (read < rawLength)
            {
                int n = deflate.Read(raw, read, rawLength - read);
                if (n <= 0)
                    throw new InvalidDataException("Chunk ended early.");
                read += n;
            }
            return raw;
        }

        /// <summary>
        /// Locates one entry inside an inflated chunk and returns its slice of <paramref name="raw"/>.
        /// </summary>
        internal static bool TryGetEntry(byte[] raw, int cp, out int offset, out int length)
        {
            offset = length = 0;
            int count = ReadInt32(raw, 0);
            int lo = 0, hi = count - 1;
            while (lo <= hi)
            {
                int mid = lo + ((hi - lo) >> 1);
                int midCp = ReadInt32(raw, 4 + 4 * mid);
                if (midCp == cp)
                {
                    int offsetsStart = 4 + 4 * count;
                    int payloadStart = offsetsStart + 4 * (count + 1);
                    int start = ReadInt32(raw, offsetsStart + 4 * mid);
                    int end = ReadInt32(raw, offsetsStart + 4 * (mid + 1));
                    offset = payloadStart + start;
                    length = end - start;
                    return true;
                }
                if (midCp < cp)
                    lo = mid + 1;
                else
                    hi = mid - 1;
            }
            return false;
        }

        private static int ReadInt32(byte[] data, int pos) =>
            data[pos] | (data[pos + 1] << 8) | (data[pos + 2] << 16) | (data[pos + 3] << 24);
    }
}
