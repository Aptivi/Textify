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

using System.IO;

namespace Textify.Data.Unicode
{
    /// <summary>
    /// An opened chunk file: the small chunk table stays resident, chunk bodies are read and inflated on demand.
    /// </summary>
    internal sealed class UnicodeChunkSource
    {
        private readonly Stream stream;
        private readonly UnicodeChunkRef[] index;
        private int lastChunk = -1;
        private byte[]? lastRaw;

        internal byte[]? GetChunkFor(int cp)
        {
            // Find the chunk for this specific character
            int chunk = UnicodeChunkFormat.FindChunk(index, cp);
            if (chunk < 0)
                return null;
            if (chunk == lastChunk)
                return lastRaw;

            // Read the compressed chunk
            var chunkRef = index[chunk];
            var compressed = new byte[chunkRef.CompressedLength];
            stream.Seek(chunkRef.Offset, SeekOrigin.Begin);
            int read = 0;
            while (read < compressed.Length)
            {
                int n = stream.Read(compressed, read, compressed.Length - read);
                if (n <= 0)
                    throw new InvalidDataException("Unicode data ended early.");
                read += n;
            }

            // Decode the chunk
            lastRaw = UnicodeChunkFormat.DecodeChunk(compressed, chunkRef.RawLength);
            lastChunk = chunk;
            return lastRaw;
        }

        internal UnicodeChunkSource(Stream stream)
        {
            // Resource streams are normally seekable. If a wrapper hands us a forward-only
            // stream, buffer the (compressed, small) file instead of failing.
            if (!stream.CanSeek)
            {
                var buffered = new MemoryStream();
                using (stream)
                    stream.CopyTo(buffered);
                stream = buffered;
            }
            stream.Seek(0, SeekOrigin.Begin);
            this.stream = stream;
            index = UnicodeChunkFormat.ReadIndex(stream);
        }
    }
}
