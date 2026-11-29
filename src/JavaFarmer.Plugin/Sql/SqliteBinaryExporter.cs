// Pure-C# RFC-Compliant SQLite 3 Binary Database File Exporter for JavaFarmer.Plugin
// Serializes all 19 live farm tables from FarmSqliteEngine into a genuine binary SQLite 3 file
// (<saveDir>/farm.sqlite) with ZERO external native DLL dependencies.
// Compatible with real Beekeeper Studio, real RStudio (DBI + RSQLite), VS Code SQLite extensions, and sqlite3.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace JavaFarmer.Plugin.Sql
{
    public static class SqliteBinaryExporter
    {
        private const int PageSize = 4096;
        private const int MaxLeafPayload = PageSize - 35; // 4061
        private const int MinLeafPayload = ((PageSize - 12) * 32 / 255) - 23; // 489
        private const int OverflowChunkSize = PageSize - 4; // 4092

        private static uint changeCounter = 1;

        /// <summary>
        /// Exports every table in <paramref name="engine"/> to a real SQLite 3 binary database file at <paramref name="outputPath"/>.
        /// Uses atomic temp-file replacement so Beekeeper Studio / RStudio never see a partial file.
        /// </summary>
        public static bool Export(FarmSqliteEngine engine, string outputPath, out string error, bool allowRetrySleep = true)
        {
            error = null;
            if (engine == null || string.IsNullOrWhiteSpace(outputPath))
            {
                error = "Invalid engine or output path.";
                return false;
            }

            try
            {
                string dir = Path.GetDirectoryName(outputPath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    Directory.CreateDirectory(dir);

                byte[] dbBytes = BuildDatabaseBytes(engine);

                string tmpPath = outputPath + "." + Guid.NewGuid().ToString("N").Substring(0, 8) + ".tmp";
                File.WriteAllBytes(tmpPath, dbBytes);

                // Replace target atomically (File.Replace) with brief retry on background threads
                // if Beekeeper Studio / RStudio holds a transient read lock.
                Exception lastEx = null;
                int maxAttempts = allowRetrySleep ? 5 : 2;
                for (int attempt = 0; attempt < maxAttempts; attempt++)
                {
                    try
                    {
                        if (File.Exists(outputPath))
                        {
                            try
                            {
                                File.Replace(tmpPath, outputPath, destinationBackupFileName: null, ignoreMetadataErrors: true);
                            }
                            catch (PlatformNotSupportedException)
                            {
                                File.Delete(outputPath);
                                File.Move(tmpPath, outputPath);
                            }
                        }
                        else
                        {
                            File.Move(tmpPath, outputPath);
                        }

                        try { if (File.Exists(tmpPath)) File.Delete(tmpPath); } catch { }
                        return true;
                    }
                    catch (IOException ex)
                    {
                        lastEx = ex;
                        if (allowRetrySleep && attempt + 1 < maxAttempts)
                            System.Threading.Thread.Sleep(40);
                    }
                }

                try { if (File.Exists(tmpPath)) File.Delete(tmpPath); } catch { }
                error = lastEx?.Message ?? "Could not replace SQLite file (locked by another app).";
                return false;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        public static byte[] BuildDatabaseBytes(FarmSqliteEngine engine)
        {
            var schemaList = engine.GetSchema();

            // Page list is 1-indexed in SQLite (pages[0] = Page 1: header + sqlite_master).
            var pages = new List<byte[]>();
            pages.Add(new byte[PageSize]); // Reserve Page 1 for sqlite_master

            var masterRows = new List<byte[]>();

            foreach (var tableSchema in schemaList)
            {
                var (cols, rows) = engine.ReadTable(tableSchema.Name);
                var colTypes = new List<string>(cols.Count);
                for (int i = 0; i < cols.Count; i++)
                {
                    string t = i < tableSchema.Columns.Count ? tableSchema.Columns[i].Type : "TEXT";
                    colTypes.Add(string.IsNullOrEmpty(t) ? "TEXT" : t);
                }

                // Encode all data records for this table
                var encodedRows = new List<(long RowId, byte[] Payload)>(rows.Count);
                for (int r = 0; r < rows.Count; r++)
                {
                    var row = rows[r];
                    byte[] payload = EncodeRowRecord(row, colTypes);
                    encodedRows.Add((r + 1L, payload));
                }

                int rootPage = WriteTableBTree(pages, encodedRows);
                string ddl = BuildCreateTableSql(tableSchema.Name, cols, colTypes);
                byte[] masterPayload = EncodeMasterRecord("table", tableSchema.Name, tableSchema.Name, rootPage, ddl);
                masterRows.Add(masterPayload);
            }

            // Persist custom user CREATE VIEW definitions in sqlite_master (rootpage = 0)
            var views = engine.GetCustomViews();
            if (views != null)
            {
                foreach (var kv in views)
                {
                    if (string.IsNullOrWhiteSpace(kv.Key) || string.IsNullOrWhiteSpace(kv.Value)) continue;
                    byte[] viewPayload = EncodeMasterRecord("view", kv.Key, kv.Key, 0, kv.Value.Trim().TrimEnd(';'));
                    masterRows.Add(viewPayload);
                }
            }

            // Write sqlite_master onto Page 1 (with 100-byte database header)
            WriteMasterPage1(pages, masterRows);

            // Fill 100-byte SQLite 3 header on Page 1
            uint cc = ++changeCounter;
            WriteDatabaseHeader(pages[0], (uint)pages.Count, cc);

            var result = new byte[pages.Count * PageSize];
            for (int i = 0; i < pages.Count; i++)
                Buffer.BlockCopy(pages[i], 0, result, i * PageSize, PageSize);
            return result;
        }

        /// <summary>
        /// Exports every live farm table as both UTF-8 .csv and .json inside <paramref name="exportsDir"/>
        /// for instant use with tidyverse readr::read_csv(), jsonlite::fromJSON(), Python pandas, or Excel.
        /// </summary>
        public static void ExportCsvAndJson(FarmSqliteEngine engine, string exportsDir)
        {
            if (engine == null || string.IsNullOrWhiteSpace(exportsDir)) return;
            try
            {
                Directory.CreateDirectory(exportsDir);
                var schemaList = engine.GetSchema();
                foreach (var tbl in schemaList)
                {
                    var (cols, rows) = engine.ReadTable(tbl.Name);

                    // 1. Write CSV
                    var csv = new StringBuilder();
                    for (int c = 0; c < cols.Count; c++)
                    {
                        if (c > 0) csv.Append(',');
                        csv.Append(EscapeCsv(cols[c]));
                    }
                    csv.Append('\n');
                    foreach (var row in rows)
                    {
                        for (int c = 0; c < cols.Count; c++)
                        {
                            if (c > 0) csv.Append(',');
                            csv.Append(EscapeCsv(c < row.Count ? row[c] : ""));
                        }
                        csv.Append('\n');
                    }
                    File.WriteAllText(Path.Combine(exportsDir, tbl.Name + ".csv"), csv.ToString(), new UTF8Encoding(false));

                    // 2. Write JSON array of objects
                    var json = new StringBuilder();
                    json.Append("[\n");
                    for (int r = 0; r < rows.Count; r++)
                    {
                        json.Append("  {");
                        var row = rows[r];
                        for (int c = 0; c < cols.Count; c++)
                        {
                            if (c > 0) json.Append(", ");
                            string colType = c < tbl.Columns.Count ? tbl.Columns[c].Type : "TEXT";
                            string raw = c < row.Count ? (row[c] ?? "") : "";
                            json.Append('"').Append(EscapeJson(cols[c])).Append("\": ");
                            if ((colType == "INTEGER" || colType == "REAL") &&
                                double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out _))
                                json.Append(raw);
                            else
                                json.Append('"').Append(EscapeJson(raw)).Append('"');
                        }
                        json.Append(r + 1 < rows.Count ? "},\n" : "}\n");
                    }
                    json.Append("]\n");
                    File.WriteAllText(Path.Combine(exportsDir, tbl.Name + ".json"), json.ToString(), new UTF8Encoding(false));
                }
            }
            catch { }
        }

        private static string EscapeCsv(string value)
        {
            string s = value ?? "";
            if (s.IndexOfAny(new[] { ',', '"', '\n', '\r' }) >= 0)
                return "\"" + s.Replace("\"", "\"\"") + "\"";
            return s;
        }

        private static string EscapeJson(string value)
        {
            if (string.IsNullOrEmpty(value)) return "";
            return value.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", "\\r").Replace("\n", "\\n").Replace("\t", "\\t");
        }

        private static string BuildCreateTableSql(string tableName, List<string> cols, List<string> colTypes)
        {
            var sb = new StringBuilder();
            sb.Append("CREATE TABLE \"");
            sb.Append(tableName.Replace("\"", "\"\""));
            sb.Append("\" (");
            for (int i = 0; i < cols.Count; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append('"');
                sb.Append(cols[i].Replace("\"", "\"\""));
                sb.Append("\" ");
                sb.Append(colTypes[i]);
            }
            sb.Append(')');
            return sb.ToString();
        }

        private static void WriteDatabaseHeader(byte[] page1, uint totalPages, uint cc)
        {
            byte[] magic = Encoding.ASCII.GetBytes("SQLite format 3\0");
            Buffer.BlockCopy(magic, 0, page1, 0, 16);
            WriteUInt16BE(page1, 16, PageSize);     // Page size (4096)
            page1[18] = 1;                          // File format write version (legacy)
            page1[19] = 1;                          // File format read version (legacy)
            page1[20] = 0;                          // Reserved space per page
            page1[21] = 64;                         // Max embedded payload fraction
            page1[22] = 32;                         // Min embedded payload fraction
            page1[23] = 32;                         // Leaf payload fraction
            WriteUInt32BE(page1, 24, cc);           // File change counter
            WriteUInt32BE(page1, 28, totalPages);   // Database size in pages
            WriteUInt32BE(page1, 32, 0);            // First freelist trunk page
            WriteUInt32BE(page1, 36, 0);            // Total freelist pages
            WriteUInt32BE(page1, 40, cc);           // Schema cookie
            WriteUInt32BE(page1, 44, 4);            // Schema format number (4)
            WriteUInt32BE(page1, 48, 0);            // Default page cache size
            WriteUInt32BE(page1, 52, 0);            // Largest root b-tree page
            WriteUInt32BE(page1, 56, 1);            // Text encoding: 1 = UTF-8
            WriteUInt32BE(page1, 60, 1);            // User version
            WriteUInt32BE(page1, 64, 0);            // Incremental vacuum mode
            WriteUInt32BE(page1, 68, 0x4A464442);   // Application ID ("JFDB")
            // bytes 72..91 remain zero
            WriteUInt32BE(page1, 92, cc);           // Version-valid-for number
            WriteUInt32BE(page1, 96, 3045000);      // SQLite version 3.45.0
        }

        private static void WriteMasterPage1(List<byte[]> pages, List<byte[]> masterPayloads)
        {
            // Build cells for sqlite_master on Page 1 (header offset = 100)
            var cells = new List<(long RowId, byte[] Cell)>(masterPayloads.Count);
            for (int i = 0; i < masterPayloads.Count; i++)
                cells.Add((i + 1L, BuildLeafCell(pages, i + 1L, masterPayloads[i])));

            // Check if all sqlite_master cells fit on Page 1 directly (always true for 12-40 tables)
            int totalBytes = 100 + 8;
            foreach (var c in cells) totalBytes += 2 + c.Cell.Length;

            if (totalBytes <= PageSize)
            {
                FillLeafPage(pages[0], 100, cells);
                return;
            }

            // Fallback: split sqlite_master across child leaf pages and make Page 1 an interior page (0x05)
            var leaves = PackLeafPages(pages, cells);
            var interiorCells = new List<byte[]>();
            for (int i = 0; i < leaves.Count - 1; i++)
                interiorCells.Add(BuildInteriorCell(leaves[i].PageNum, leaves[i].MaxRowId));
            FillInteriorPage(pages[0], 100, leaves[leaves.Count - 1].PageNum, interiorCells);
        }

        private static int WriteTableBTree(List<byte[]> pages, List<(long RowId, byte[] Payload)> rows)
        {
            if (rows.Count == 0)
            {
                byte[] emptyLeaf = new byte[PageSize];
                FillLeafPage(emptyLeaf, 0, new List<(long, byte[])>());
                pages.Add(emptyLeaf);
                return pages.Count;
            }

            var cells = new List<(long RowId, byte[] Cell)>(rows.Count);
            foreach (var r in rows)
                cells.Add((r.RowId, BuildLeafCell(pages, r.RowId, r.Payload)));

            var currentLevel = PackLeafPages(pages, cells);

            // Build interior B-tree levels upward until a single root page remains
            while (currentLevel.Count > 1)
            {
                var nextLevel = new List<(int PageNum, long MaxRowId)>();
                int idx = 0;
                while (idx < currentLevel.Count)
                {
                    var group = new List<(int PageNum, long MaxRowId)>();
                    int used = 12; // Interior page header (12 bytes)
                    while (idx < currentLevel.Count)
                    {
                        var child = currentLevel[idx];
                        // Last child in an interior page goes into the 4-byte rightmost pointer (0 cell bytes)
                        int cellNeed = 2 + 4 + VarintSize(child.MaxRowId);
                        if (group.Count > 0 && used + cellNeed > PageSize)
                            break;
                        group.Add(child);
                        if (group.Count > 1)
                            used += 2 + 4 + VarintSize(group[group.Count - 2].MaxRowId);
                        idx++;
                    }

                    // Edge case: if a single leftover child would be alone, merge or create 1-child interior
                    int rightMostPage = group[group.Count - 1].PageNum;
                    long groupMaxRowId = group[group.Count - 1].MaxRowId;
                    var icells = new List<byte[]>(Math.Max(0, group.Count - 1));
                    for (int i = 0; i < group.Count - 1; i++)
                        icells.Add(BuildInteriorCell(group[i].PageNum, group[i].MaxRowId));

                    byte[] interiorPage = new byte[PageSize];
                    FillInteriorPage(interiorPage, 0, rightMostPage, icells);
                    pages.Add(interiorPage);
                    nextLevel.Add((pages.Count, groupMaxRowId));
                }
                currentLevel = nextLevel;
            }

            return currentLevel[0].PageNum;
        }

        private static List<(int PageNum, long MaxRowId)> PackLeafPages(List<byte[]> pages, List<(long RowId, byte[] Cell)> cells)
        {
            var leafPages = new List<(int PageNum, long MaxRowId)>();
            int idx = 0;
            while (idx < cells.Count)
            {
                var chunk = new List<(long RowId, byte[] Cell)>();
                int used = 8; // Leaf header = 8 bytes
                while (idx < cells.Count)
                {
                    int need = 2 + cells[idx].Cell.Length;
                    if (chunk.Count > 0 && used + need > PageSize)
                        break;
                    chunk.Add(cells[idx]);
                    used += need;
                    idx++;
                }

                byte[] leaf = new byte[PageSize];
                FillLeafPage(leaf, 0, chunk);
                pages.Add(leaf);
                leafPages.Add((pages.Count, chunk[chunk.Count - 1].RowId));
            }
            return leafPages;
        }

        private static byte[] BuildLeafCell(List<byte[]> pages, long rowId, byte[] payload)
        {
            int payloadLen = payload.Length;
            int inlineLen = payloadLen;
            int firstOverflowPage = 0;

            if (payloadLen > MaxLeafPayload)
            {
                int k = MinLeafPayload + ((payloadLen - MinLeafPayload) % OverflowChunkSize);
                inlineLen = k <= MaxLeafPayload ? k : MinLeafPayload;
                firstOverflowPage = WriteOverflowChain(pages, payload, inlineLen);
            }

            var ms = new MemoryStream(16 + inlineLen + (firstOverflowPage > 0 ? 4 : 0));
            WriteVarint(ms, payloadLen);
            WriteVarint(ms, rowId);
            ms.Write(payload, 0, inlineLen);
            if (firstOverflowPage > 0)
            {
                byte[] ptr = new byte[4];
                WriteUInt32BE(ptr, 0, (uint)firstOverflowPage);
                ms.Write(ptr, 0, 4);
            }
            return ms.ToArray();
        }

        private static int WriteOverflowChain(List<byte[]> pages, byte[] payload, int startOffset)
        {
            int remaining = payload.Length - startOffset;
            int chunkCount = (remaining + OverflowChunkSize - 1) / OverflowChunkSize;
            int firstPageNum = pages.Count + 1;

            int pos = startOffset;
            for (int c = 0; c < chunkCount; c++)
            {
                byte[] ov = new byte[PageSize];
                int nextPage = (c + 1 < chunkCount) ? (firstPageNum + c + 1) : 0;
                WriteUInt32BE(ov, 0, (uint)nextPage);
                int take = Math.Min(OverflowChunkSize, payload.Length - pos);
                Buffer.BlockCopy(payload, pos, ov, 4, take);
                pos += take;
                pages.Add(ov);
            }
            return firstPageNum;
        }

        private static byte[] BuildInteriorCell(int leftChildPage, long keyRowId)
        {
            var ms = new MemoryStream(16);
            byte[] p = new byte[4];
            WriteUInt32BE(p, 0, (uint)leftChildPage);
            ms.Write(p, 0, 4);
            WriteVarint(ms, keyRowId);
            return ms.ToArray();
        }

        private static void FillLeafPage(byte[] page, int hdrOffset, List<(long RowId, byte[] Cell)> cells)
        {
            int contentPos = PageSize;
            int cellCount = cells.Count;
            var ptrs = new int[cellCount];

            for (int i = 0; i < cellCount; i++)
            {
                byte[] c = cells[i].Cell;
                contentPos -= c.Length;
                Buffer.BlockCopy(c, 0, page, contentPos, c.Length);
                ptrs[i] = contentPos;
            }

            page[hdrOffset + 0] = 0x0D; // Table leaf B-tree page
            WriteUInt16BE(page, hdrOffset + 1, 0); // First freeblock
            WriteUInt16BE(page, hdrOffset + 3, (ushort)cellCount);
            WriteUInt16BE(page, hdrOffset + 5, (ushort)(contentPos == 65536 ? 0 : contentPos));
            page[hdrOffset + 7] = 0; // Fragmented free bytes

            int ptrOffset = hdrOffset + 8;
            for (int i = 0; i < cellCount; i++)
                WriteUInt16BE(page, ptrOffset + i * 2, (ushort)ptrs[i]);
        }

        private static void FillInteriorPage(byte[] page, int hdrOffset, int rightMostChildPage, List<byte[]> cells)
        {
            int contentPos = PageSize;
            int cellCount = cells.Count;
            var ptrs = new int[cellCount];

            for (int i = 0; i < cellCount; i++)
            {
                byte[] c = cells[i];
                contentPos -= c.Length;
                Buffer.BlockCopy(c, 0, page, contentPos, c.Length);
                ptrs[i] = contentPos;
            }

            page[hdrOffset + 0] = 0x05; // Table interior B-tree page
            WriteUInt16BE(page, hdrOffset + 1, 0);
            WriteUInt16BE(page, hdrOffset + 3, (ushort)cellCount);
            WriteUInt16BE(page, hdrOffset + 5, (ushort)(contentPos == 65536 ? 0 : contentPos));
            page[hdrOffset + 7] = 0;
            WriteUInt32BE(page, hdrOffset + 8, (uint)rightMostChildPage);

            int ptrOffset = hdrOffset + 12;
            for (int i = 0; i < cellCount; i++)
                WriteUInt16BE(page, ptrOffset + i * 2, (ushort)ptrs[i]);
        }

        private static byte[] EncodeMasterRecord(string objType, string name, string tblName, int rootPage, string ddl)
        {
            var values = new object[] { objType, name, tblName, (long)rootPage, ddl };
            return EncodeTypedRecord(values);
        }

        private static byte[] EncodeRowRecord(List<string> row, List<string> colTypes)
        {
            var values = new object[colTypes.Count];
            for (int i = 0; i < colTypes.Count; i++)
            {
                string raw = i < row.Count ? row[i] : null;
                if (raw == null)
                {
                    values[i] = null;
                    continue;
                }

                string colType = colTypes[i];
                if (colType.Equals("INTEGER", StringComparison.OrdinalIgnoreCase))
                {
                    if (long.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out long lv))
                        values[i] = lv;
                    else if (double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double dv) && !double.IsNaN(dv) && !double.IsInfinity(dv))
                        values[i] = (long)Math.Round(dv);
                    else if (raw.Equals("true", StringComparison.OrdinalIgnoreCase))
                        values[i] = 1L;
                    else if (raw.Equals("false", StringComparison.OrdinalIgnoreCase))
                        values[i] = 0L;
                    else
                        values[i] = raw;
                }
                else if (colType.Equals("REAL", StringComparison.OrdinalIgnoreCase))
                {
                    if (double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double dv) && !double.IsNaN(dv) && !double.IsInfinity(dv))
                        values[i] = dv;
                    else
                        values[i] = raw;
                }
                else
                {
                    values[i] = raw;
                }
            }
            return EncodeTypedRecord(values);
        }

        private static byte[] EncodeTypedRecord(object[] values)
        {
            var serialTypes = new List<long>(values.Length);
            var body = new MemoryStream(128);

            foreach (var v in values)
            {
                if (v == null)
                {
                    serialTypes.Add(0);
                }
                else if (v is long lv)
                {
                    if (lv == 0) serialTypes.Add(8);
                    else if (lv == 1) serialTypes.Add(9);
                    else if (lv >= -128 && lv <= 127)
                    {
                        serialTypes.Add(1);
                        body.WriteByte((byte)(lv & 0xFF));
                    }
                    else if (lv >= -32768 && lv <= 32767)
                    {
                        serialTypes.Add(2);
                        WriteIntBE(body, lv, 2);
                    }
                    else if (lv >= -8388608 && lv <= 8388607)
                    {
                        serialTypes.Add(3);
                        WriteIntBE(body, lv, 3);
                    }
                    else if (lv >= -2147483648L && lv <= 2147483647L)
                    {
                        serialTypes.Add(4);
                        WriteIntBE(body, lv, 4);
                    }
                    else if (lv >= -140737488355328L && lv <= 140737488355327L)
                    {
                        serialTypes.Add(5);
                        WriteIntBE(body, lv, 6);
                    }
                    else
                    {
                        serialTypes.Add(6);
                        WriteIntBE(body, lv, 8);
                    }
                }
                else if (v is double dv)
                {
                    serialTypes.Add(7);
                    long bits = BitConverter.DoubleToInt64Bits(dv);
                    WriteIntBE(body, bits, 8);
                }
                else
                {
                    byte[] utf8 = Encoding.UTF8.GetBytes(v.ToString());
                    serialTypes.Add(13L + 2L * utf8.Length);
                    body.Write(utf8, 0, utf8.Length);
                }
            }

            var typesStream = new MemoryStream(32);
            foreach (long st in serialTypes)
                WriteVarint(typesStream, st);
            byte[] typesBytes = typesStream.ToArray();

            int hdrLen = typesBytes.Length + VarintSize(typesBytes.Length + 1);
            while (VarintSize(hdrLen) + typesBytes.Length != hdrLen)
                hdrLen = typesBytes.Length + VarintSize(hdrLen);

            var record = new MemoryStream(hdrLen + (int)body.Length);
            WriteVarint(record, hdrLen);
            record.Write(typesBytes, 0, typesBytes.Length);
            byte[] bodyBytes = body.ToArray();
            record.Write(bodyBytes, 0, bodyBytes.Length);
            return record.ToArray();
        }

        private static void WriteIntBE(Stream s, long value, int byteCount)
        {
            for (int i = byteCount - 1; i >= 0; i--)
                s.WriteByte((byte)((value >> (i * 8)) & 0xFF));
        }

        private static int VarintSize(long value)
        {
            ulong v = unchecked((ulong)value);
            if (v <= 0x7FUL) return 1;
            if (v <= 0x3FFFUL) return 2;
            if (v <= 0x1FFFFFUL) return 3;
            if (v <= 0x0FFFFFFFUL) return 4;
            if (v <= 0x07FFFFFFFFUL) return 5;
            if (v <= 0x03FFFFFFFFFFUL) return 6;
            if (v <= 0x01FFFFFFFFFFFFUL) return 7;
            if (v <= 0x00FFFFFFFFFFFFFFUL) return 8;
            return 9;
        }

        private static void WriteVarint(Stream s, long value)
        {
            ulong v = unchecked((ulong)value);
            if (v <= 0x7FUL)
            {
                s.WriteByte((byte)v);
                return;
            }
            if ((v & 0xFF00000000000000UL) != 0)
            {
                byte[] buf9 = new byte[9];
                buf9[8] = (byte)(v & 0xFF);
                v >>= 8;
                for (int i = 7; i >= 0; i--)
                {
                    buf9[i] = (byte)((v & 0x7F) | 0x80);
                    v >>= 7;
                }
                s.Write(buf9, 0, 9);
                return;
            }

            byte[] tmp = new byte[9];
            int n = 0;
            tmp[n++] = (byte)(v & 0x7F);
            v >>= 7;
            while (v != 0)
            {
                tmp[n++] = (byte)((v & 0x7F) | 0x80);
                v >>= 7;
            }
            for (int i = n - 1; i >= 0; i--)
                s.WriteByte(tmp[i]);
        }

        private static void WriteUInt16BE(byte[] buf, int offset, ushort val)
        {
            buf[offset] = (byte)((val >> 8) & 0xFF);
            buf[offset + 1] = (byte)(val & 0xFF);
        }

        private static void WriteUInt32BE(byte[] buf, int offset, uint val)
        {
            buf[offset] = (byte)((val >> 24) & 0xFF);
            buf[offset + 1] = (byte)((val >> 16) & 0xFF);
            buf[offset + 2] = (byte)((val >> 8) & 0xFF);
            buf[offset + 3] = (byte)(val & 0xFF);
        }
    }
}
