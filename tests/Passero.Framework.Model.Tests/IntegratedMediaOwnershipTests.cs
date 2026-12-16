using System;
using System.IO;
using System.Reflection;
using Passero.Framework.Controls;
using Xunit;

namespace Passero.Framework.Model.Tests;

public sealed class IntegratedMediaOwnershipTests
{
    [Theory]
    [InlineData("none")]
    [InlineData("web")]
    [InlineData("camera")]
    [InlineData("file")]
    public void ParentDisposalRetainsOnlyAcceptedMediaAndLeavesExternalFileAlone(string selected)
    {
        string directory = Path.Combine(Path.GetTempPath(), "passero-integrated-media-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            string web = Path.Combine(directory, "web.png");
            string camera = Path.Combine(directory, "camera.jpg");
            string external = Path.Combine(directory, "caller-owned.jpg");
            File.WriteAllText(web, "web fixture");
            File.WriteAllText(camera, "camera fixture");
            File.WriteAllText(external, "external fixture");
            using var form = new VideoImageAcquireForm();
            Set(form, "mWeb_RealFileName", web);
            Set(form, "mCamera_RealFileName", camera);
            Set(form, "mIsOk", selected != "none");
            Set(form, "mRealFileName", selected == "web" ? web : selected == "camera" ? camera : external);
            form.Dispose();
            form.Dispose();

            Assert.Equal(selected == "web", File.Exists(web));
            Assert.Equal(selected == "camera", File.Exists(camera));
            Assert.Equal("external fixture", File.ReadAllText(external));
            Assert.Equal("", Get(form, "mWeb_RealFileName"));
            Assert.Equal("", Get(form, "mCamera_RealFileName"));
            if (selected == "web") Assert.Equal(web, form.RealFileName);
            if (selected == "camera") Assert.Equal(camera, form.RealFileName);
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    private static FieldInfo Field(string name) =>
        typeof(VideoImageAcquireForm).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)
        ?? throw new InvalidOperationException("Missing integration field: " + name);

    private static void Set(VideoImageAcquireForm form, string name, object value) => Field(name).SetValue(form, value);
    private static object? Get(VideoImageAcquireForm form, string name) => Field(name).GetValue(form);
}
