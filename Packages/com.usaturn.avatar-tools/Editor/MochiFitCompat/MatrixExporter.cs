using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;

namespace Usaturn.EditorTools.MochiFitCompat
{
    internal enum MatrixExportFormat { Csv, Tsv, Json }

    internal static class MatrixExporter
    {
        [DataContract]
        private sealed class Table
        {
            [DataMember(Name = "columns", Order = 0)] public string[] Columns;
            [DataMember(Name = "rows", Order = 1)] public Row[] Rows;
        }

        [DataContract]
        private sealed class Row
        {
            [DataMember(Name = "source", Order = 0)] public string Source;
            [DataMember(Name = "scores", Order = 1)] public Cell[] Scores;
        }

        [DataContract]
        private sealed class Cell
        {
            [DataMember(Name = "score", Order = 0)] public int Score;
            [DataMember(Name = "adjustedScore", Order = 1)] public int? AdjustedScore;
            [DataMember(Name = "adjustmentBasis", Order = 2, EmitDefaultValue = false)] public string AdjustmentBasis;
        }

        internal static string FormatScore(int score, int? adjustedScore)
        {
            return adjustedScore.HasValue ? $"{score}%({adjustedScore.Value}%)" : $"{score}%";
        }

        internal static void Save(string path, MatrixExportFormat format, IReadOnlyList<AvatarBodyProfile> profiles,
            IReadOnlyList<int> rowIndices, Func<AvatarBodyProfile, AvatarBodyProfile, (int score, int? adjustedScore, bool measured)> evaluate)
        {
            var table = new Table { Columns = new string[profiles.Count], Rows = new Row[rowIndices.Count] };
            for (int column = 0; column < profiles.Count; column++)
                table.Columns[column] = profiles[column].displayName;

            for (int row = 0; row < rowIndices.Count; row++)
            {
                int sourceIndex = rowIndices[row];
                var source = profiles[sourceIndex];
                var scores = new Cell[profiles.Count];
                for (int column = 0; column < profiles.Count; column++)
                {
                    if (sourceIndex == column) continue;
                    var (score, adjusted, measured) = evaluate(source, profiles[column]);
                    scores[column] = new Cell
                    {
                        Score = score,
                        AdjustedScore = adjusted,
                        AdjustmentBasis = adjusted.HasValue ? (measured ? "measuredShape" : "circumferenceEstimate") : null,
                    };
                }
                table.Rows[row] = new Row { Source = source.displayName, Scores = scores };
            }

            // 既存の書き出しファイルは、新しいファイルが完成してから置き換える。
            string destination = Path.GetFullPath(path);
            string temporary = Path.Combine(Path.GetDirectoryName(destination), Guid.NewGuid().ToString("N") + ".tmp");
            var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            try
            {
                using (output)
                {
                    if (format == MatrixExportFormat.Json)
                    {
                        using (var json = JsonReaderWriterFactory.CreateJsonWriter(output, new UTF8Encoding(false), false, true, "  "))
                            new DataContractJsonSerializer(typeof(Table)).WriteObject(json, table);
                    }
                    else
                    {
                        using (var writer = new StreamWriter(output, new UTF8Encoding(true), 4096, true))
                            WriteDelimited(writer, table, format == MatrixExportFormat.Csv ? ',' : '\t');
                    }
                }

                if (File.Exists(destination)) File.Replace(temporary, destination, null);
                else File.Move(temporary, destination);
            }
            finally
            {
                File.Delete(temporary);
            }
        }

        private static void WriteDelimited(TextWriter writer, Table table, char delimiter)
        {
            writer.NewLine = "\r\n";
            writer.Write("変換元 / 変換先");
            foreach (string target in table.Columns)
            {
                writer.Write(delimiter);
                WriteField(writer, target, delimiter);
            }
            writer.WriteLine();

            foreach (var row in table.Rows)
            {
                WriteField(writer, row.Source, delimiter);
                foreach (var cell in row.Scores)
                {
                    writer.Write(delimiter);
                    if (cell != null) writer.Write(FormatScore(cell.Score, cell.AdjustedScore));
                }
                writer.WriteLine();
            }
        }

        private static void WriteField(TextWriter writer, string value, char delimiter)
        {
            if (string.IsNullOrEmpty(value)) return;
            // 表計算ソフトでアバター名が数式として解釈されないようにする。
            string text = value.TrimStart();
            if (text.Length > 0 && "=+-@＝＋－＠".IndexOf(text[0]) >= 0)
                value = "'" + value;

            if (value.IndexOf(delimiter) < 0 && value.IndexOf('"') < 0 && value.IndexOf('\r') < 0 && value.IndexOf('\n') < 0)
            {
                writer.Write(value);
                return;
            }

            writer.Write('"');
            writer.Write(value.Replace("\"", "\"\""));
            writer.Write('"');
        }
    }
}
