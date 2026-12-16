using System;
using System.ComponentModel;
using System.Drawing;
using Wisej.Web;

namespace PasseroDemo.Views
{
    public partial class frmAuthorDEV
    {
        private void ApplyPhoneResponsiveProfiles()
        {
            var resources = new Wisej.Resources.ComponentResourceManager(typeof(frmAuthorDEV));
            foreach (var control in new Control[] { txt_email, txt_zip, txt_state, txt_city, txt_address, txt_au_id, txt_phone, txt_au_fname, txt_au_lname, textBox1, textBox2, textBox3, textBox4 })
            {
                if (!(resources.GetObject(control.Name + ".PhoneLocation") is Point location))
                    throw new InvalidOperationException("Missing Phone location for " + control.Name);

                SetPhoneLocation(control, location);
            }
        }

        // Recreate the original Phone location using Wisej's profile collection;
        // never load a serialized ResponsiveProfile from a resource.
        internal static void SetPhoneLocation(Control control, Point location)
        {
            var profiles = control.ResponsiveProfiles;
            var profile = profiles.Create("Phone");
            if (!profiles.Contains("Phone"))
                profiles.Add(profile);

            var property = TypeDescriptor.GetProperties(profile)["Location"];
            if (property == null || property.IsReadOnly || property.PropertyType != typeof(Point))
                throw new InvalidOperationException("Wisej Phone profile does not expose a writable Location.");

            property.SetValue(profile, location);
        }
    }
}
