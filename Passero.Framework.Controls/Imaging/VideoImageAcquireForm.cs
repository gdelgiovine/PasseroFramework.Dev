using Microsoft.VisualBasic.CompilerServices;
using System;
using System.Linq;
using Wisej.Web;

namespace Passero.Framework.Controls
{


    public partial class VideoImageAcquireForm
    {

        private bool mIsOk = false;
        private AcquiredObjectTypes mFile_AcquiredObjectType = AcquiredObjectTypes.Null;
        private AcquiredObjectTypes mCamera_AcquiredObjectType = AcquiredObjectTypes.Null;
        private AcquiredObjectTypes mWeb_AcquiredObjectType = AcquiredObjectTypes.Null;
        private string mFile_FileName = "";
        private string mFile_RealFileName = "";
        private string mCamera_FileName = "";
        private string mCamera_RealFileName = "";
        private string mWeb_FileName = "";
        private string mWeb_RealFileName = "";
        private string mCamera_ContentType = "";
        private string mFile_ContentType = "";
        private string mWeb_ContentType = "";
        private long mFile_ContentLenght = 0;
        private long mCamera_ContentLenght = 0;
        private long mWeb_ContentLenght = 0;



        public VideoImageAcquireForm()
        {

            // This call is required by the designer.
            InitializeComponent();
            // Add any initialization after the InitializeComponent() call.

        }

        public VideoImageAcquireForm(Form CallerForm)
        {
            // This call is required by the designer.
            InitializeComponent();
            this.CallerForm = CallerForm;
            // Add any initialization after the InitializeComponent() call.
        }
        public enum AcquiredObjectTypes : int
        {
            Null = 0,
            Image = 1,
            Video = 2
        }
        public enum ObjectTypesToAcquire : int
        {
            Image = 1,
            Video = 2,
            ImageOrVideo = 3
        }


        private AcquiredObjectTypes mAcquiredObjectType = AcquiredObjectTypes.Null;
        public AcquiredObjectTypes AcquiredObjectType
        {
            get
            {
                return mAcquiredObjectType;
            }
            set
            {
                mAcquiredObjectType = value;
            }
        }

        private ObjectTypesToAcquire mObjectTypeToAcquire = ObjectTypesToAcquire.ImageOrVideo;
        public ObjectTypesToAcquire ObjectTypeToAcquire
        {
            get
            {
                return mObjectTypeToAcquire;
            }
            set
            {
                mObjectTypeToAcquire = value;
            }
        }


        private Form mCallerForm = null;

        public Form CallerForm
        {
            get
            {
                return mCallerForm;
            }
            set
            {
                mCallerForm = value;
                if (mCallerForm is not null)
                {
                    mCallerForm.Enabled = false;
                }
            }
        }

        private string mApplicationTempPath;
        public string ApplicationTempPath
        {
            get
            {
                return mApplicationTempPath;
            }
            set
            {
                mApplicationTempPath = value;
            }
        }


        private System.Drawing.Imaging.ImageFormat mImageFormat = System.Drawing.Imaging.ImageFormat.Jpeg;
        public System.Drawing.Imaging.ImageFormat ImageFormat
        {
            get
            {
                return mImageFormat;
            }
            set
            {
                mImageFormat = value;
            }
        }

        private string mAllowedFileType = "";
        public string AllowedFileType
        {
            get
            {
                return mAllowedFileType;
            }
            set
            {
                mAllowedFileType = value;
                if (!string.IsNullOrEmpty(mAllowedFileType))
                {
                    switch (mObjectTypeToAcquire)
                    {
                        case ObjectTypesToAcquire.Image:
                            {
                                Upload1.AllowedFileTypes = "image/*";
                                break;
                            }
                        case ObjectTypesToAcquire.Video:
                            {
                                Upload1.AllowedFileTypes = "video/*";
                                break;
                            }
                        case ObjectTypesToAcquire.ImageOrVideo:
                            {
                                Upload1.AllowedFileTypes = "image/*,video/*";
                                break;
                            }
                    }
                }
            }
        }


        private string mFileName;
        public string FileName
        {
            get
            {
                return mFileName;
            }
            set
            {
                mFileName = value;
            }
        }


        private string mRealFileName;
        public string RealFileName
        {
            get
            {
                return mRealFileName;
            }
            set
            {
                mRealFileName = value;
            }
        }

        private string mVideoSourceURL;
        public string VideoSourceURL
        {
            get
            {
                return mVideoSourceURL;
            }
            set
            {
                mVideoSourceURL = value;
            }
        }
        private string mContentType;
        public string ContentType
        {
            get
            {
                return mContentType;
            }
            set
            {
                mContentType = value;
            }
        }

        private long mContentLenght;
        public long ContentLenght
        {
            get
            {
                return mContentLenght;
            }
            set
            {
                mContentLenght = value;
            }
        }

        public enum Sources : int
        {
            File = 1,
            Camera = 2,
            FileAndCamera = 3,
            Web = 4
        }

        public byte[] ImageToByteArray()
        {
            return SystemDrawingHelper.imageToByteArray(PictureBoxFile.Image);

        }

        public System.IO.Stream ImageStream()
        {
            System.IO.Stream stream = null;
            PictureBoxFile.Image.Save(stream, mImageFormat);
            return stream;
        }

        private Sources mSource = (Sources)((int)Sources.Camera + (int)Sources.File);

        public Sources Source
        {
            get
            {
                return mSource;
            }
            set
            {
                mSource = value;
                if (Conversions.ToBoolean(mSource & Sources.File))
                {
                    TabPageFromFile.Hidden = false;
                }
                else
                {
                    TabPageFromFile.Hidden = true;
                }
                if (Conversions.ToBoolean(mSource & Sources.Camera))
                {
                    TabPageFromCamera.Hidden = false;
                }
                else
                {
                    TabPageFromCamera.Hidden = true;
                }

            }
        }

        // The helper performs all network and file validation before the form
        // exposes the result. Keep the existing synchronous event contract.
        private bool DownloadFileFromWeb(string URL)
        {
            SecureMediaDownload.Result downloaded = null;
            try
            {
                ClearWebDownload(false);
                if (string.IsNullOrWhiteSpace(URL))
                    return false;

                bool allowImage = mObjectTypeToAcquire == ObjectTypesToAcquire.Image ||
                    mObjectTypeToAcquire == ObjectTypesToAcquire.ImageOrVideo;
                bool allowVideo = mObjectTypeToAcquire == ObjectTypesToAcquire.Video ||
                    mObjectTypeToAcquire == ObjectTypesToAcquire.ImageOrVideo;
                downloaded = SecureMediaDownload.CreateDefault().DownloadAsync(
                    URL, Application.MapPath(mApplicationTempPath), allowImage, allowVideo)
                    .GetAwaiter().GetResult();

                mWeb_RealFileName = downloaded.Path;
                mWeb_FileName = downloaded.FileName;
                mWeb_ContentType = downloaded.ContentType;
                mWeb_ContentLenght = downloaded.Length;
                mWeb_AcquiredObjectType = downloaded.IsImage
                    ? AcquiredObjectTypes.Image : AcquiredObjectTypes.Video;

                // Serve the validated raster/video file from the existing temporary
                // web directory. Do not decode untrusted raster bytes server-side.
                string preview = ApplicationTempPath.TrimEnd('/', '\\') + "/" +
                    System.IO.Path.GetFileName(downloaded.Path);
                if (downloaded.IsImage)
                {
                    PictureBoxWeb.ImageSource = preview;
                    PictureBoxWeb.Visible = true;
                }
                else
                {
                    VideoWeb.SourceURL = preview;
                    VideoWeb.Visible = true;
                }

                return true;
            }
            catch (Exception ex)
            {
                // Do not display or log user-controlled URLs, response content,
                // internal addresses, physical paths or credentials.
                System.Diagnostics.Trace.TraceWarning("Passero media download failed: " + ex.GetType().Name);
                try { ClearWebDownload(false); }
                finally
                {
                    if (downloaded != null) SecureMediaDownload.DeleteTemporary(downloaded.Path);
                }
                MessageBox.Show("Impossibile acquisire il contenuto multimediale dalla destinazione indicata.", Text);
                return false;
            }
        }

        // Only files created by the web acquisition are owned here. A selected
        // and accepted result is transferred to the caller, not deleted.
        private void ClearWebDownload(bool preserveAcceptedFile)
        {
            string previous = mWeb_RealFileName;
            mWeb_RealFileName = "";
            mWeb_FileName = "";
            mWeb_ContentType = "";
            mWeb_ContentLenght = 0;
            mWeb_AcquiredObjectType = AcquiredObjectTypes.Null;
            try
            {
                PictureBoxWeb.Image = null;
                PictureBoxWeb.ImageSource = "";
                PictureBoxWeb.Visible = false;
                VideoWeb.SourceURL = "";
                VideoWeb.Visible = false;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.TraceWarning("Passero media preview cleanup failed: " + ex.GetType().Name);
            }
            finally
            {
                if (!preserveAcceptedFile) SecureMediaDownload.DeleteTemporary(previous);
            }
        }

        private void ImageAcquire_Load(object sender, EventArgs e)
        {


            if (CallerForm is not null)
            {
                CallerForm.Enabled = false;
            }
            btn_OpenCamera.Location = btn_Upload.Location;
            btn_OpenCamera.Visible = false;
            btn_WebDownload.Location = btn_Upload.Location;
            btn_WebDownload.Visible = false;


            VideoFile.Visible = false;
            VideoFile.Dock = DockStyle.Fill;
            PictureBoxFile.Visible = false;
            PictureBoxFile.Dock = DockStyle.Fill;


            VideoCamera.Visible = false;
            VideoCamera.Dock = DockStyle.Fill;
            PictureBoxCamera.Visible = false;
            PictureBoxCamera.Dock = DockStyle.Fill;

            VideoWeb.Visible = false;
            VideoWeb.Dock = DockStyle.Fill;
            PictureBoxWeb.Visible = false;
            PictureBoxWeb.Dock = DockStyle.Fill;


            TabControl.SelectedIndex = 0;

        }

        private void Upload1_Uploaded(object sender, UploadedEventArgs e)
        {

            PictureBoxFile.Visible = false;
            VideoFile.Visible = false;


            mFile_ContentType = e.Files[0].ContentType;
            mFile_ContentLenght = (int)e.Files[0].ContentLength;
            mFile_FileName = e.Files[0].FileName;
            mFile_RealFileName = Application.MapPath(mApplicationTempPath) + @"\" + Guid.NewGuid().ToString() + System.IO.Path.GetExtension(mFile_FileName);

            e.Files[0].SaveAs(mFile_RealFileName);

            if (mFile_ContentType.StartsWith("image"))
            {
                mFile_AcquiredObjectType = AcquiredObjectTypes.Image;
                PictureBoxFile.Image = System.Drawing.Image.FromStream(e.Files[0].InputStream);
                PictureBoxFile.Dock = DockStyle.Fill;
                PictureBoxFile.Visible = true;
            }

            if (mFile_ContentType.StartsWith("video"))
            {
                mFile_AcquiredObjectType = AcquiredObjectTypes.Video;
                VideoFile.SourceURL = ApplicationTempPath + "/" + System.IO.Path.GetFileName(mFile_RealFileName);
                VideoFile.Visible = true;

            }


        }

        private void btn_Upload_Click(object sender, EventArgs e)
        {

            if (string.IsNullOrEmpty(AllowedFileType))
            {
                switch (mObjectTypeToAcquire)
                {
                    case ObjectTypesToAcquire.Image:
                        {
                            Upload1.AllowedFileTypes = "image/*";
                            break;
                        }
                    case ObjectTypesToAcquire.Video:
                        {
                            Upload1.AllowedFileTypes = "video/*";
                            break;
                        }
                    case ObjectTypesToAcquire.ImageOrVideo:
                        {
                            Upload1.AllowedFileTypes = "image/*,video/*";
                            break;
                        }
                }
            }

            Upload1.AllowMultipleFiles = false;
            Upload1.UploadFiles();
        }

        private bool _mediaCapturesReleased;

        private void ReleaseMediaCaptures()
        {
            if (_mediaCapturesReleased)
                return;
            _mediaCapturesReleased = true;

            bool acceptedWebFile = mIsOk && !string.IsNullOrEmpty(mWeb_RealFileName) &&
                string.Equals(mRealFileName, mWeb_RealFileName, StringComparison.OrdinalIgnoreCase);
            bool acceptedCameraFile = mIsOk && !string.IsNullOrEmpty(mCamera_RealFileName) &&
                string.Equals(mRealFileName, mCamera_RealFileName, StringComparison.OrdinalIgnoreCase);
            try
            {
                ClearWebDownload(acceptedWebFile);
            }
            finally
            {
                ClearCameraCapture(acceptedCameraFile);
            }
        }

        private void ImageAcquire_FormClosed(object sender, FormClosedEventArgs e)
        {

            ReleaseMediaCaptures();
            VideoFile.Dispose();
            PictureBoxFile.Image = null;

            if (CallerForm is not null)
            {
                CallerForm.Enabled = true;
                CallerForm.Focus();
            }

            Dispose();

        }

        private void btn_OK_Click(object sender, EventArgs e)
        {

            switch (TabControl.SelectedTab.Name ?? "")
            {

                case var @case when @case == (TabPageFromFile.Name ?? ""):
                    {
                        mAcquiredObjectType = mFile_AcquiredObjectType;
                        mFileName = mFile_FileName;
                        mRealFileName = mFile_RealFileName;
                        mContentType = mFile_ContentType;
                        mContentLenght = mFile_ContentLenght;
                        mVideoSourceURL = VideoFile.SourceURL;
                        break;
                    }
                case var case1 when case1 == (TabPageFromCamera.Name ?? ""):
                    {
                        mAcquiredObjectType = mCamera_AcquiredObjectType;
                        mFileName = mCamera_FileName;
                        mRealFileName = mCamera_RealFileName;
                        mContentType = mCamera_ContentType;
                        mContentLenght = mCamera_ContentLenght;
                        mVideoSourceURL = VideoCamera.SourceURL;
                        break;
                    }
                case var case2 when case2 == (TabPageFromWeb.Name ?? ""):
                    {
                        mAcquiredObjectType = mWeb_AcquiredObjectType;
                        mFileName = mWeb_FileName;
                        mRealFileName = mWeb_RealFileName;
                        mContentType = mWeb_ContentType;
                        mContentLenght = mWeb_ContentLenght;
                        mVideoSourceURL = VideoWeb.SourceURL;
                        break;
                    }

                default:
                    {
                        break;
                    }
            }

            switch (mAcquiredObjectType)
            {
                case AcquiredObjectTypes.Video:
                    {
                        mIsOk = true;
                        break;
                    }
                case AcquiredObjectTypes.Image:
                    {
                        mIsOk = true;
                        break;
                    }

                default:
                    {
                        mIsOk = false;
                        break;
                    }
            }

            Close();

        }

        private void btn_Cancel_Click(object sender, EventArgs e)
        {

            mIsOk = false;
            Close();

        }



        private void TabControl_SelectedIndexChanged(object sender, EventArgs e)
        {


            switch (TabControl.SelectedTab.Name ?? "")
            {
                case var @case when @case == (TabPageFromFile.Name ?? ""):
                    {
                        btn_OpenCamera.Visible = false;
                        btn_Upload.Visible = true;
                        btn_WebDownload.Visible = false;
                        break;
                    }


                case var case1 when case1 == (TabPageFromCamera.Name ?? ""):
                    {
                        btn_OpenCamera.Visible = true;
                        btn_Upload.Visible = false;
                        btn_WebDownload.Visible = false;
                        break;
                    }

                case var case2 when case2 == (TabPageFromWeb.Name ?? ""):
                    {
                        btn_OpenCamera.Visible = false;
                        btn_Upload.Visible = false;
                        btn_WebDownload.Visible = true;
                        break;
                    }

                default:
                    {
                        break;
                    }

            }

        }
        private void ciao()
        {

        }
        private void btn_OpenCamera_Click(object sender, EventArgs e)
        {
            // Previous camera results belong to this dialog until accepted.
            ClearCameraCapture(false);

            using (var cameraForm = new CameraForm())
            {
                if (string.IsNullOrEmpty(mFileName))
                    mFileName = Guid.NewGuid().ToString();
                cameraForm.MaxRecordTime = 5;
                cameraForm.FileName = mFileName;
                cameraForm.RealFileName = "";
                if (!string.IsNullOrWhiteSpace(ApplicationTempPath))
                    cameraForm.ApplicationTempPath = ApplicationTempPath;
                cameraForm.ObjectTypeToAcquire = (CameraForm.ObjectTypesToAcquire)mObjectTypeToAcquire;

                string ownedResult = null;
                System.Drawing.Image preview = null;
                try
                {
                    cameraForm.ShowDialog();
                    if (cameraForm.AcquiredObjectType == CameraForm.AcquiredObjectTypes.Null)
                        return;

                    ownedResult = cameraForm.RealFileName;
                    if (cameraForm.AcquiredObjectType == CameraForm.AcquiredObjectTypes.Image)
                    {
                        // A detached preview; no open file or retained MemoryStream.
                        using (var source = System.Drawing.Image.FromFile(ownedResult))
                            preview = new System.Drawing.Bitmap(source);
                        PictureBoxCamera.Image = preview;
                        PictureBoxCamera.SizeMode = PictureBoxSizeMode.Zoom;
                        PictureBoxCamera.Visible = true;
                        mCamera_AcquiredObjectType = AcquiredObjectTypes.Image;
                    }
                    else
                    {
                        VideoCamera.SourceURL = cameraForm.VideoSourceURL;
                        VideoCamera.Visible = true;
                        mCamera_AcquiredObjectType = AcquiredObjectTypes.Video;
                    }

                    mCamera_FileName = cameraForm.FileName;
                    mCamera_RealFileName = ownedResult;
                    mCamera_ContentType = cameraForm.ContentType;
                    mCamera_ContentLenght = cameraForm.ContentLenght;
                    ownedResult = null;
                    preview = null;
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Trace.TraceWarning("Camera preview failed: " + ex.GetType().Name);
                    // Clear any partial preview and preserve the original error diagnostics.
                    if (ReferenceEquals(PictureBoxCamera.Image, preview))
                        preview = null; // ClearCameraCapture owns the assigned preview
                    ClearCameraCapture(false);
                    MessageBox.Show("Unable to preview the camera media.", Text);
                }
                finally
                {
                    // CameraForm transfers the captured image to its caller.
                    cameraForm.CameraImage?.Dispose();
                    cameraForm.CameraImage = null;
                    preview?.Dispose();
                    CameraCaptureFiles.DeleteOwned(ownedResult);
                }
            }
        }

        private void ClearCameraCapture(bool preserveAcceptedFile)
        {
            string previous = mCamera_RealFileName;
            mCamera_RealFileName = "";
            mCamera_FileName = "";
            mCamera_ContentType = "";
            mCamera_ContentLenght = 0;
            mCamera_AcquiredObjectType = AcquiredObjectTypes.Null;
            System.Drawing.Image preview = null;
            try
            {
                preview = PictureBoxCamera.Image;
                PictureBoxCamera.Image = null;
                PictureBoxCamera.Visible = false;
                VideoCamera.SourceURL = "";
                VideoCamera.Visible = false;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.TraceWarning("Camera preview cleanup failed: " + ex.GetType().Name);
            }
            finally
            {
                preview?.Dispose();
                if (!preserveAcceptedFile) CameraCaptureFiles.DeleteOwned(previous);
            }
        }

        private void CameraAcquire_Closed(object sender, EventArgs e)
        {
            if (mIsOk == false)
            {
                if (!string.IsNullOrEmpty(mRealFileName))
                {
                    if (System.IO.File.Exists(mRealFileName))
                    {
                        System.IO.File.Delete(mRealFileName);
                    }
                    mRealFileName = "";
                }

            }
        }

        private void TextBox1_ToolClick(object sender, ToolClickEventArgs e)
        {
            txt_SourceURL.Text = "";
            ClearWebDownload(false);
        }

        private void btn_WebDownload_Click(object sender, EventArgs e)
        {

            DownloadFileFromWeb(txt_SourceURL.Text);


        }
    }
}