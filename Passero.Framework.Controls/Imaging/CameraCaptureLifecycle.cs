using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;

namespace Passero.Framework.Controls
{
    // One acquisition per form instance. Late browser callbacks cannot
    // publish a result once the form has been closed or disposed.
    internal enum CameraCaptureStage { Idle, TakingPhoto, Recording, AwaitingUpload, SavingVideo, Completed, Closed }

    internal sealed class CameraCaptureLifecycle
    {
        private readonly object sync = new object();
        private CameraCaptureStage stage;

        internal CameraCaptureStage Stage
        {
            get { lock (sync) return stage; }
        }

        internal bool TryMove(CameraCaptureStage expected, CameraCaptureStage next)
        {
            lock (sync)
            {
                if (stage != expected) return false;
                stage = next;
                return true;
            }
        }

        internal bool TryComplete(CameraCaptureStage expected, Action publish)
        {
            lock (sync)
            {
                if (stage != expected) return false;
                publish();
                stage = CameraCaptureStage.Completed;
                return true;
            }
        }

        internal CameraCaptureStage Close()
        {
            lock (sync)
            {
                var previous = stage;
                stage = CameraCaptureStage.Closed;
                return previous;
            }
        }

        internal static bool TryRecordDuration(string value, out TimeSpan duration)
        {
            // Matches the existing designer's 1–60 minute input contract.
            if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int minutes)
                && minutes >= 1 && minutes <= 60)
            {
                duration = TimeSpan.FromMinutes(minutes);
                return true;
            }
            duration = TimeSpan.Zero;
            return false;
        }
    }

    internal static class CameraCaptureFiles
    {
        internal sealed class Result
        {
            internal string Path { get; }
            internal string FileName => System.IO.Path.GetFileName(Path);
            internal long Length { get; }
            internal Result(string path, long length) { Path = path; Length = length; }
        }

        internal static string NormalizeName(string name, string extension)
        {
            if (string.IsNullOrWhiteSpace(name))
                return Guid.NewGuid().ToString("N") + extension;

            // Only a leaf filename is allowed. Reject Windows device names
            // and unsafe characters regardless of the host platform.
            if (name.Length > 200 || name == "." || name == ".." ||
                name.IndexOfAny(new[] { '/', '\\', ':', '*', '?', '"', '<', '>', '|', '%', '#' }) >= 0 ||
                name.Any(char.IsControl) || name.EndsWith(".", StringComparison.Ordinal) ||
                name.EndsWith(" ", StringComparison.Ordinal))
                throw new InvalidDataException("Invalid capture filename.");
            string stem = System.IO.Path.GetFileNameWithoutExtension(name);
            if (string.IsNullOrWhiteSpace(stem) || stem.EndsWith(".", StringComparison.Ordinal) ||
                stem.EndsWith(" ", StringComparison.Ordinal))
                throw new InvalidDataException("Invalid capture filename.");

            string device = stem.Split('.')[0].TrimEnd().ToUpperInvariant();
            if (device == "CON" || device == "PRN" || device == "AUX" || device == "NUL" ||
                device == "CONIN$" || device == "CONOUT$" ||
                (device.Length == 4 && (device.StartsWith("COM", StringComparison.Ordinal) ||
                 device.StartsWith("LPT", StringComparison.Ordinal)) &&
                 ("123456789¹²³".IndexOf(device[3]) >= 0)))
                throw new InvalidDataException("Invalid capture filename.");

            return stem + extension;
        }

        internal static Result SavePhoto(string directory, string name, Image image)
        {
            if (image == null) throw new InvalidDataException("No camera image was returned.");
            return Save(directory, NormalizeName(name, ".jpg"), output => image.Save(output, ImageFormat.Jpeg));
        }

        internal static Result SaveVideo(string directory, string name, Stream input, string contentType, long length)
        {
            string mime = (contentType ?? "").Split(';')[0].Trim();
            // The Wisej 4.1 camera JS constructs a new Blob without a type,
            // so real browser uploads may carry application/octet-stream.
            if (input == null || !input.CanRead || length <= 0 ||
                !(string.Equals(mime, "video/webm", StringComparison.OrdinalIgnoreCase) ||
                  string.Equals(mime, "application/octet-stream", StringComparison.OrdinalIgnoreCase) ||
                  mime.Length == 0))
                throw new InvalidDataException("Invalid camera video upload.");

            // Validate EBML header and its WebM DocType in the initial prefix.
            // Not a full media decoder. Read a bounded prefix even for a
            // non-seekable upload stream and write it exactly once.
            byte[] header = new byte[(int)Math.Min(length, 4096L)];
            int read = 0;
            while (read < header.Length)
            {
                int n = input.Read(header, read, header.Length - read);
                if (n == 0) throw new InvalidDataException("Incomplete camera video upload.");
                read += n;
            }
            if (!IsWebMHeader(header))
                throw new InvalidDataException("Invalid camera video signature.");

            return Save(directory, NormalizeName(name, ".webm"), output =>
            {
                output.Write(header, 0, header.Length);
                var buffer = new byte[81920];
                long total = header.Length;
                int n;
                while ((n = input.Read(buffer, 0, buffer.Length)) != 0)
                {
                    if (n > length - total) throw new InvalidDataException("Camera video length mismatch.");
                    output.Write(buffer, 0, n);
                    total += n;
                }
                if (total != length) throw new InvalidDataException("Camera video length mismatch.");
            });
        }

        private static bool IsWebMHeader(byte[] header)
        {
            if (header.Length < 12 || header[0] != 0x1a || header[1] != 0x45 ||
                header[2] != 0xdf || header[3] != 0xa3)
                return false;
            // Decode the EBML header size (VINT) to avoid mistaking later
            // media bytes for the document type.
            int offset = 4;
            if (!ReadEbmlSize(header, ref offset, header.Length, out int size) ||
                size > header.Length - offset)
                return false;
            int end = offset + size;
            while (offset < end)
            {
                int first = header[offset++];
                int mask = 0x80, width = 1;
                while (mask != 0 && (first & mask) == 0) { mask >>= 1; width++; }
                if (mask == 0 || width > 4 || width - 1 > end - offset)
                    return false;
                uint id = (uint)first;
                for (int i = 1; i < width; i++) id = (id << 8) | header[offset++];
                if (!ReadEbmlSize(header, ref offset, end, out int valueSize) || valueSize > end - offset)
                    return false;
                if (id == 0x4282)
                    return valueSize == 4 && header[offset] == 119 && header[offset + 1] == 101 &&
                        header[offset + 2] == 98 && header[offset + 3] == 109;
                offset += valueSize;
            }
            return false;
        }

        private static bool ReadEbmlSize(byte[] bytes, ref int offset, int end, out int size)
        {
            size = 0;
            if (offset >= end) return false;
            int first = bytes[offset++], mask = 0x80, width = 1;
            while (mask != 0 && (first & mask) == 0) { mask >>= 1; width++; }
            if (mask == 0 || width > 8 || width - 1 > end - offset) return false;
            long value = first & (mask - 1);
            for (int i = 1; i < width; i++) value = (value << 8) | bytes[offset++];
            if (value > int.MaxValue || value == (1L << (width * 7)) - 1) return false;
            size = (int)value;
            return true;
        }

        private static Result Save(string directory, string name, Action<Stream> write)
        {
            if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
                throw new DirectoryNotFoundException("Camera temporary directory unavailable.");

            // Same-directory staging permits a no-overwrite rename without
            // a second copy of a potentially large recording.
            string staging = System.IO.Path.Combine(directory, ".passero-camera-" + Guid.NewGuid().ToString("N") + ".capture");
            bool owned = false;
            try
            {
                long length;
                using (var output = new FileStream(staging, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920))
                {
                    owned = true;
                    write(output);
                    length = output.Length;
                    if (length <= 0) throw new InvalidDataException("Empty camera capture.");
                }

                string final = System.IO.Path.Combine(directory, name);
                // Do not remove/overwrite any existing file, including another
                // session's capture. The actual chosen name is returned.
                for (int attempt = 0; attempt < 4; attempt++)
                {
                    try
                    {
                        File.Move(staging, final);
                        owned = false;
                        return new Result(final, length);
                    }
                    catch (IOException) when (File.Exists(final))
                    {
                        final = System.IO.Path.Combine(directory,
                            System.IO.Path.GetFileNameWithoutExtension(name) + "-" +
                            Guid.NewGuid().ToString("N") + System.IO.Path.GetExtension(name));
                    }
                }
                throw new IOException("Unable to allocate a unique camera capture filename.");
            }
            finally
            {
                if (owned) DeleteOwned(staging);
            }
        }

        internal static void DeleteOwned(string path)
        {
            if (string.IsNullOrEmpty(path)) return;
            try { File.Delete(path); }
            catch (IOException) { Trace.TraceWarning("Camera capture cleanup failed."); }
            catch (UnauthorizedAccessException) { Trace.TraceWarning("Camera capture cleanup denied."); }
        }
    }
}
