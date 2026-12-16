using System.ComponentModel;
using System.Drawing;
using System.Globalization;
using System.Reflection;
using System.Resources;
using PasseroDemo.Views;
using Wisej.Web;
using Xunit;

namespace Passero.Framework.Responsive.Tests;

public sealed class Phase32ResponsiveResourceTests
{
    [Fact]
    public void PhoneLocationsMatchLegacyCoordinatesInBothCulturesAndPopulateProfile()
    {
        var resources = new ResourceManager(typeof(frmAuthorDEV));
        var setter = typeof(frmAuthorDEV).GetMethod("SetPhoneLocation",
            BindingFlags.Static | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("Missing Phone profile initializer.");

        var expected = new Dictionary<string, Point>
        {
            ["textBox1"] = new Point(5, 206),
            ["textBox4"] = new Point(5, 246),
            ["txt_au_fname"] = new Point(5, 85),
            ["txt_state"] = new Point(92, 166),
            ["txt_phone"] = new Point(5, 246),
            ["textBox3"] = new Point(5, 206),
            ["txt_email"] = new Point(5, 246),
            ["txt_zip"] = new Point(5, 166),
            ["txt_au_id"] = new Point(5, 5),
            ["txt_city"] = new Point(5, 126),
            ["txt_address"] = new Point(5, 206),
            ["textBox2"] = new Point(5, 5),
            ["txt_au_lname"] = new Point(6, 45),
        };

        foreach (var culture in new[] { CultureInfo.InvariantCulture, CultureInfo.GetCultureInfo("it") })
        {
            foreach (var item in expected)
            {
                var location = Assert.IsType<Point>(resources.GetObject(item.Key + ".PhoneLocation", culture));
                Assert.Equal(item.Value, location);
                Assert.Null(resources.GetObject(item.Key + ".ResponsiveProfiles", culture));

                using var control = new TextBox { Name = item.Key, Location = new Point(400, 300) };
                setter.Invoke(null, new object[] { control, location });
                Assert.True(control.ResponsiveProfiles.Contains("Phone"));
                var profile = control.ResponsiveProfiles["Phone"];
                var property = TypeDescriptor.GetProperties(profile)["Location"];
                Assert.NotNull(property);
                Assert.Equal(location, Assert.IsType<Point>(property.GetValue(profile)));
                // Repeated initialization must replace rather than duplicate profiles.
                setter.Invoke(null, new object[] { control, location });
                Assert.Single(control.ResponsiveProfiles.Where(p => p.Name == "Phone"));
                Assert.Equal(new Point(400, 300), control.Location);
            }
        }
    }
}
