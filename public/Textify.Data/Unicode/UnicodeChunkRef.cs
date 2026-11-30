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

namespace Textify.Data.Unicode
{
    internal readonly struct UnicodeChunkRef
    {
        internal readonly int FirstCp;
        internal readonly long Offset;
        internal readonly int CompressedLength;
        internal readonly int RawLength;

        internal UnicodeChunkRef(int firstCp, long offset, int compressedLength, int rawLength)
        {
            FirstCp = firstCp;
            Offset = offset;
            CompressedLength = compressedLength;
            RawLength = rawLength;
        }
    }
}
