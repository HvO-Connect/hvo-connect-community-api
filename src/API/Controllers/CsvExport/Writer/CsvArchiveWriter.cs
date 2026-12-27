using System.IO.Compression;
using API.Controllers.CsvExport.Models.Internal;
using HVO.Domain;

namespace API.Controllers.CsvExport.Writer;

public sealed class CsvArchiveWriter
{
    public byte[] WriteArchive(
        IReadOnlyCollection<GeneratedCsvFile> files)
    {
        ArgumentNullException.ThrowIfNull(files);

        if (files.Count == 0)
        {
            throw new InvalidOperationException(
                "No CSV files were generated.");
        }

        using var outputStream = new MemoryStream();

        using (var archive = new ZipArchive(
                   outputStream,
                   ZipArchiveMode.Create,
                   leaveOpen: true))
        {
            foreach (var file in files)
            {
                // PDFs are already compressed.
                var entry = archive.CreateEntry(
                    file.FileName,
                    file.FileName.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)
                        ? CompressionLevel.NoCompression
                        : CompressionLevel.Fastest);
                // ZIP files store the time without a time zone, so the local time is used.
                entry.LastWriteTime = new DateTimeOffset(LocalDateTimeParser.LocalNow(), TimeSpan.Zero);

                using var entryStream = entry.Open();
                entryStream.Write(file.Content, 0, file.Content.Length);
            }
        }

        return outputStream.ToArray();
    }
}