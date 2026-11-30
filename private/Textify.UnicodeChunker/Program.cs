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
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Xml;
using Terminaux.Writer.ConsoleWriters;
using Textify.Data.Unicode;

namespace Textify.UnicodeChunker
{
    internal class Program
    {
        static int Main(string[] args)
        {
            if (args.Length < 2)
            {
                TextWriterRaw.WriteErrorPlain("Usage: Textify.UnicodeChunker <input.xml|input.zip> <output.bin> [entriesPerChunk=32]");
                return 1;
            }

            // Get the input and the output path, as well as the entries per chunk
            string inputPath = args[0];
            string outputPath = args[1];
            int entriesPerChunk = args.Length > 2 ? int.Parse(args[2], CultureInfo.InvariantCulture) : 32;
            if (entriesPerChunk < 1)
            {
                TextWriterRaw.WriteErrorPlain("entriesPerChunk must be at least 1.");
                return 1;
            }

            // Get the UCD .xml file and open its stream, unpacking the XML file when needed.
            ZipArchive? zip = null;
            Stream input;
            if (inputPath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                zip = ZipFile.OpenRead(inputPath);
                var entry = zip.Entries.FirstOrDefault(e => e.Name.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
                    ?? throw new InvalidDataException("No .xml entry in the ZIP.");
                input = entry.Open();
            }
            else
                input = File.OpenRead(inputPath);

            // Necessary variables to build chunks
            var chunks = new List<UnicodeEncodedChunk>();
            var cps = new List<int>(entriesPerChunk);
            var items = new List<byte[]>(entriesPerChunk);
            long entries = 0, rawXmlBytes = 0, compressedBytes = 0;
            int lastCp = -1, maxRaw = 0;

            // Helper function to add a chunk to the list of chunks
            void Flush()
            {
                if (cps.Count == 0)
                    return;
                var chunk = UnicodeChunkFormat.EncodeChunk(cps, items);
                chunks.Add(chunk);
                compressedBytes += chunk.Data.Length;
                maxRaw = Math.Max(maxRaw, chunk.RawLength);
                cps.Clear();
                items.Clear();
            }

            using (input)
            using (var reader = XmlReader.Create(input))
            {
                reader.MoveToContent();
                while (!reader.EOF)
                {
                    // Same selection rule as the old handler: <char cp="..."> elements only.
                    // (<reserved>, <noncharacter>, <surrogate> and range elements were never indexed.)
                    if (reader.NodeType == XmlNodeType.Element && reader.LocalName == "char")
                    {
                        string? cpText = reader.GetAttribute("cp");
                        if (cpText is null || !int.TryParse(cpText, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int cp))
                        {
                            reader.Skip();
                            continue;
                        }
                        if (cp <= lastCp)
                            throw new InvalidDataException($"Code points are not strictly ascending at {cpText} (after {lastCp:X4}).");
                        lastCp = cp;

                        // Get the XML for the character
                        byte[] xml = Encoding.UTF8.GetBytes(reader.ReadOuterXml());
                        cps.Add(cp);
                        items.Add(xml);
                        entries++;
                        rawXmlBytes += xml.Length;
                        if (cps.Count == entriesPerChunk)
                            Flush();
                    }
                    else
                        reader.Read();
                }
            }
            Flush();
            zip?.Dispose();

            // Write the final result
            using (var output = File.Create(outputPath))
                UnicodeChunkFormat.WriteFile(output, chunks);

            long fileSize = new FileInfo(outputPath).Length;
            Console.WriteLine($"Entries:        {entries:N0}");
            Console.WriteLine($"Chunks:         {chunks.Count:N0} ({entriesPerChunk} entries each)");
            Console.WriteLine($"XML payload:    {rawXmlBytes / 1048576.0:N1} MiB");
            Console.WriteLine($"Output file:    {fileSize / 1048576.0:N1} MiB");
            Console.WriteLine($"Largest chunk:  {maxRaw / 1024.0:N1} KiB inflated");
            return 0;
        }
    }
}
