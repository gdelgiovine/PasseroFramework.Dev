using System;
using System.IO;
using System.Drawing;
using System.Drawing.Imaging;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Passero.Framework.Controls;
using Xunit;

namespace Passero.Framework.Model.Tests;

public sealed class Phase28CameraLifecycleTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "passero-camera-test-" + Guid.NewGuid().ToString("N"));
    // Minimal EBML header with WebM DocType, followed by fixture payload.
    // These are streaming/container-policy tests, not video decoder tests.
    private static readonly byte[] WebM = { 0x1a, 0x45, 0xdf, 0xa3, 0x87, 0x42, 0x82, 0x84, 119, 101, 98, 109, 1, 2, 3 };

    public Phase28CameraLifecycleTests() => Directory.CreateDirectory(directory);
    public void Dispose() => Directory.Delete(directory, recursive: true);

    [Theory]
    [InlineData("photo.png", ".jpg", "photo.jpg")]
    [InlineData("photo.jpg", ".webm", "photo.webm")]
    [InlineData("report.v2.png", ".jpg", "report.v2.jpg")]
    [InlineData("capture", ".webm", "capture.webm")]
    public void ExtensionIsActuallyReplaced(string name, string extension, string expected)
        => Assert.Equal(expected, CameraCaptureFiles.NormalizeName(name, extension));

    [Theory]
    [InlineData("../bad.jpg")]
    [InlineData("..\\bad.jpg")]
    [InlineData("C:\\bad.jpg")]
    [InlineData("file.jpg:stream")]
    [InlineData("CON.png")]
    [InlineData("COM1.jpg")]
    [InlineData("LPT2.other.jpg")]
    [InlineData("NUL")]
    [InlineData("capture.")]
    [InlineData("capture ")]
    [InlineData("capture%2fother")]
    public void UnsafeFileNameRejected(string name)
        => Assert.Throws<InvalidDataException>(() => CameraCaptureFiles.NormalizeName(name, ".jpg"));

    [Fact]
    public void EmptyFileNameUsesNewSafeName()
    {
        var a = CameraCaptureFiles.NormalizeName("", ".jpg");
        var b = CameraCaptureFiles.NormalizeName("", ".jpg");
        Assert.EndsWith(".jpg", a);
        Assert.NotEqual(a, b);
    }

    [Fact]
    public void PhotoReallyUsesJpegAndDoesNotOverwriteExistingFile()
    {
        string original = Path.Combine(directory, "photo.jpg");
        File.WriteAllText(original, "existing");
        using var bitmap = new Bitmap(8, 8);
        var result = CameraCaptureFiles.SavePhoto(directory, "photo.png", bitmap);
        Assert.NotEqual(original, result.Path);
        Assert.EndsWith(".jpg", result.FileName);
        Assert.Equal("existing", File.ReadAllText(original));
        Assert.Equal(new FileInfo(result.Path).Length, result.Length);
        using var decoded = Image.FromFile(result.Path);
        Assert.Equal(ImageFormat.Jpeg.Guid, decoded.RawFormat.Guid);
        Assert.Equal(8, decoded.Width);
        Assert.Equal(2, Directory.GetFiles(directory).Length);
    }

    [Fact]
    public void NullImageAndMissingDirectoryDoNotCreateOutput()
    {
        Assert.Throws<InvalidDataException>(() => CameraCaptureFiles.SavePhoto(directory, "photo.jpg", null!));
        using var bitmap = new Bitmap(8, 8);
        Assert.Throws<DirectoryNotFoundException>(() =>
            CameraCaptureFiles.SavePhoto(Path.Combine(directory, "missing"), "photo.jpg", bitmap));
        Assert.Empty(Directory.GetFiles(directory));
    }

    [Theory]
    [InlineData("video/webm")]
    [InlineData("video/webm;codecs=vp8")]
    [InlineData("application/octet-stream")]
    [InlineData("")]
    public void CameraBlobIsStreamedWithoutTextEncodingOrClosingBorrowedStream(string mime)
    {
        using var source = new MemoryStream(WebM);
        var result = CameraCaptureFiles.SaveVideo(directory, "clip.mp4", source, mime, WebM.LongLength);
        Assert.True(source.CanRead);
        Assert.Equal("clip.webm", result.FileName);
        Assert.Equal(WebM.LongLength, result.Length);
        Assert.Equal(WebM, File.ReadAllBytes(result.Path));
        Assert.Single(Directory.GetFiles(directory));
    }

    [Theory]
    [InlineData("text/html")]
    [InlineData("video/mp4")]
    [InlineData("image/jpeg")]
    public void OtherMimeTypesDoNotBecomeWebM(string mime)
    {
        using var source = new MemoryStream(WebM);
        Assert.Throws<InvalidDataException>(() => CameraCaptureFiles.SaveVideo(directory, "clip.webm", source, mime, WebM.LongLength));
        Assert.Empty(Directory.GetFiles(directory));
    }

    [Fact]
    public void GenericBinaryWithNonWebMDocTypeIsRejected()
    {
        var bytes = (byte[])WebM.Clone();
        bytes[8] = 120;
        using var source = new MemoryStream(bytes);
        Assert.Throws<InvalidDataException>(() => CameraCaptureFiles.SaveVideo(directory, "clip.webm", source, "application/octet-stream", bytes.Length));
        Assert.Empty(Directory.GetFiles(directory));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(1)]
    public void EmptyOrIncorrectDeclaredLengthLeavesNoOutput(int delta)
    {
        long declared = delta == 0 ? 0 : WebM.LongLength + delta;
        using var source = new MemoryStream(WebM);
        Assert.Throws<InvalidDataException>(() => CameraCaptureFiles.SaveVideo(directory, "clip.webm", source, "video/webm", declared));
        Assert.Empty(Directory.GetFiles(directory));
    }

    [Fact]
    public void LargeNonSeekableStreamUsesBoundedReadsAndPreservesEveryByte()
    {
        byte[] bytes = new byte[2 * 1024 * 1024];
        Array.Copy(WebM, bytes, WebM.Length);
        for (int i = WebM.Length; i < bytes.Length; i++) bytes[i] = (byte)(i % 251);
        using var input = new ShortReadStream(bytes);
        var result = CameraCaptureFiles.SaveVideo(directory, "large", input, "video/webm", bytes.LongLength);
        Assert.True(input.MaxRead <= 81920);
        Assert.Equal(bytes, File.ReadAllBytes(result.Path));
        Assert.Single(Directory.GetFiles(directory));
    }

    [Fact]
    public void InterruptedCopyRemovesStagingAndRetainsExistingFile()
    {
        string original = Path.Combine(directory, "clip.webm");
        File.WriteAllText(original, "existing");
        byte[] bytes = new byte[8192];
        Array.Copy(WebM, bytes, WebM.Length);
        using var input = new ShortReadStream(bytes, failAfter: 5000);
        Assert.Throws<IOException>(() => CameraCaptureFiles.SaveVideo(directory, "clip.webm", input, "video/webm", bytes.LongLength));
        Assert.Equal("existing", File.ReadAllText(original));
        Assert.Single(Directory.GetFiles(directory));
    }

    private sealed class ShortReadStream : Stream
    {
        private readonly MemoryStream inner;
        private readonly int failAfter;
        internal int MaxRead { get; private set; }
        internal ShortReadStream(byte[] bytes, int failAfter = int.MaxValue) { inner = new MemoryStream(bytes); this.failAfter = failAfter; }
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count)
        {
            MaxRead = Math.Max(MaxRead, count);
            if (inner.Position >= failAfter) throw new IOException("injected failure");
            return inner.Read(buffer, offset, Math.Min(count, 1024));
        }
        public override void Flush() => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        protected override void Dispose(bool disposing) { if (disposing) inner.Dispose(); base.Dispose(disposing); }
    }

    [Fact]
    public void TwoSessionsUsingSameNameCannotOverwriteEachOther()
    {
        var first = Task.Run(() =>
        {
            using var input = new MemoryStream(WebM);
            return CameraCaptureFiles.SaveVideo(directory, "shared", input, "video/webm", WebM.LongLength);
        });
        var second = Task.Run(() =>
        {
            using var input = new MemoryStream(WebM);
            return CameraCaptureFiles.SaveVideo(directory, "shared", input, "video/webm", WebM.LongLength);
        });
        Task.WaitAll(first, second);
        Assert.NotEqual(first.Result.Path, second.Result.Path);
        Assert.Equal(2, Directory.GetFiles(directory).Length);
        Assert.Equal(WebM, File.ReadAllBytes(first.Result.Path));
        Assert.Equal(WebM, File.ReadAllBytes(second.Result.Path));
    }

    [Theory]
    [InlineData("1", 1)]
    [InlineData("5", 5)]
    [InlineData("60", 60)]
    public void ExistingMinuteRangeIncludesSixty(string text, int minutes)
    {
        Assert.True(CameraCaptureLifecycle.TryRecordDuration(text, out var duration));
        Assert.Equal(TimeSpan.FromMinutes(minutes), duration);
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("0")]
    [InlineData("61")]
    [InlineData("-1")]
    public void InvalidRecordingDurationIsRejected(string text)
        => Assert.False(CameraCaptureLifecycle.TryRecordDuration(text, out _));

    [Fact]
    public void OnlyOnePhotoCanCompleteAndClosedPhotoCannotPublish()
    {
        var state = new CameraCaptureLifecycle();
        Assert.True(state.TryMove(CameraCaptureStage.Idle, CameraCaptureStage.TakingPhoto));
        Assert.False(state.TryMove(CameraCaptureStage.Idle, CameraCaptureStage.TakingPhoto));
        Assert.Equal(CameraCaptureStage.TakingPhoto, state.Close());
        Assert.False(state.TryComplete(CameraCaptureStage.TakingPhoto, () => throw new Exception("late publish")));
        Assert.Equal(CameraCaptureStage.Closed, state.Stage);
    }

    [Fact]
    public void VideoStopAndUploadAreEachAcceptedOnce()
    {
        var state = new CameraCaptureLifecycle();
        int publishes = 0;
        Assert.True(state.TryMove(CameraCaptureStage.Idle, CameraCaptureStage.Recording));
        Assert.False(state.TryMove(CameraCaptureStage.AwaitingUpload, CameraCaptureStage.SavingVideo));
        Assert.True(state.TryMove(CameraCaptureStage.Recording, CameraCaptureStage.AwaitingUpload));
        Assert.False(state.TryMove(CameraCaptureStage.Recording, CameraCaptureStage.AwaitingUpload));
        Assert.True(state.TryMove(CameraCaptureStage.AwaitingUpload, CameraCaptureStage.SavingVideo));
        Assert.False(state.TryMove(CameraCaptureStage.AwaitingUpload, CameraCaptureStage.SavingVideo));
        Assert.True(state.TryComplete(CameraCaptureStage.SavingVideo, () => publishes++));
        Assert.False(state.TryComplete(CameraCaptureStage.SavingVideo, () => publishes++));
        Assert.Equal(1, publishes);
        Assert.Equal(CameraCaptureStage.Completed, state.Close());
    }

    [Fact]
    public void CancellationDuringSavingRejectsResultAndLateDuplicate()
    {
        var state = new CameraCaptureLifecycle();
        state.TryMove(CameraCaptureStage.Idle, CameraCaptureStage.Recording);
        state.TryMove(CameraCaptureStage.Recording, CameraCaptureStage.AwaitingUpload);
        state.TryMove(CameraCaptureStage.AwaitingUpload, CameraCaptureStage.SavingVideo);
        Assert.Equal(CameraCaptureStage.SavingVideo, state.Close());
        Assert.False(state.TryComplete(CameraCaptureStage.SavingVideo, () => throw new Exception("late publish")));
        Assert.False(state.TryMove(CameraCaptureStage.AwaitingUpload, CameraCaptureStage.SavingVideo));
    }

    [Fact]
    public void DirectFormDisposalDoesNotDeleteCallerSuppliedPathOrPublishResult()
    {
        string existing = Path.Combine(directory, "external.jpg");
        File.WriteAllText(existing, "caller-owned");
        var form = new CameraForm { RealFileName = existing };
        var field = typeof(CameraForm).GetField("capture", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var state = Assert.IsType<CameraCaptureLifecycle>(field.GetValue(form));
        Assert.True(state.TryMove(CameraCaptureStage.Idle, CameraCaptureStage.TakingPhoto));
        form.Dispose();
        Assert.Equal(CameraCaptureStage.Closed, state.Stage);
        Assert.Equal(CameraForm.AcquiredObjectTypes.Null, form.AcquiredObjectType);
        Assert.Equal("caller-owned", File.ReadAllText(existing));
        Assert.False(state.TryComplete(CameraCaptureStage.TakingPhoto, () => throw new Exception("late publish")));
    }

    [Fact]
    public void CompletedFormDisposalPreservesTransferredFile()
    {
        string existing = Path.Combine(directory, "accepted.webm");
        File.WriteAllBytes(existing, WebM);
        var form = new CameraForm();
        var field = typeof(CameraForm).GetField("capture", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var state = Assert.IsType<CameraCaptureLifecycle>(field.GetValue(form));
        state.TryMove(CameraCaptureStage.Idle, CameraCaptureStage.TakingPhoto);
        Assert.True(state.TryComplete(CameraCaptureStage.TakingPhoto, () =>
        {
            form.RealFileName = existing;
            form.AcquiredObjectType = CameraForm.AcquiredObjectTypes.Image;
            form.ContentLenght = WebM.Length;
        }));
        form.Dispose();
        Assert.Equal(existing, form.RealFileName);
        Assert.Equal(CameraForm.AcquiredObjectTypes.Image, form.AcquiredObjectType);
        Assert.True(File.Exists(existing));
    }
}
