using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Wisej.Web;

namespace Passero.Framework.Controls
{
    /// <summary>
    /// 
    /// </summary>
    /// <seealso cref="Wisej.Web.Form" />
    public partial class CameraForm : Form
    {
        /// <summary>
        /// Gets or sets the camera image.
        /// </summary>
        /// <value>
        /// The camera image.
        /// </value>
        public System.Drawing.Image CameraImage { get; set; }
        /// <summary>
        /// Gets or sets the camera video.
        /// </summary>
        /// <value>
        /// The camera video.
        /// </value>
        public System.IO.StreamWriter CameraVideo { get; set; }
        /// <summary>
        /// Gets or sets the name of the real file.
        /// </summary>
        /// <value>
        /// The name of the real file.
        /// </value>
        public string RealFileName { get; set; }
        /// <summary>
        /// Gets or sets the name of the file.
        /// </summary>
        /// <value>
        /// The name of the file.
        /// </value>
        public string FileName { get; set; }
        /// <summary>
        /// Gets or sets the type of the content.
        /// </summary>
        /// <value>
        /// The type of the content.
        /// </value>
        public string ContentType { get; set; } = "image/jpeg";
        /// <summary>
        /// Gets or sets the content lenght.
        /// </summary>
        /// <value>
        /// The content lenght.
        /// </value>
        public long ContentLenght { get; set; } = 0;
        /// <summary>
        /// Gets or sets the video source URL.
        /// </summary>
        /// <value>
        /// The video source URL.
        /// </value>
        public string VideoSourceURL { get; set; } = "";
        /// <summary>
        /// Gets or sets the type of the acquired object.
        /// </summary>
        /// <value>
        /// The type of the acquired object.
        /// </value>
        public AcquiredObjectTypes AcquiredObjectType { get; set; } = AcquiredObjectTypes.Null;
        /// <summary>
        /// Gets or sets the object type to acquire.
        /// </summary>
        /// <value>
        /// The object type to acquire.
        /// </value>
        public ObjectTypesToAcquire ObjectTypeToAcquire { get; set; } = ObjectTypesToAcquire.ImageOrVideo;
        /// <summary>
        /// Gets or sets the application temporary path.
        /// </summary>
        /// <value>
        /// The application temporary path.
        /// </value>
        public string ApplicationTempPath { get; set; } = "temp";
        /// <summary>
        /// Gets or sets the maximum record time.
        /// </summary>
        /// <value>
        /// The maximum record time.
        /// </value>
        public int MaxRecordTime { get; set; } = 5;
        /// <summary>
        /// Gets or sets the take photo text.
        /// </summary>
        /// <value>
        /// The take photo text.
        /// </value>
        public string TakePhotoText { get; set; } = "Take Photo";
        /// <summary>
        /// Gets or sets the start record video text.
        /// </summary>
        /// <value>
        /// The start record video text.
        /// </value>
        public string StartRecordVideoText { get; set; } = "Record Video";
        /// <summary>
        /// Gets or sets the stop record video text.
        /// </summary>
        /// <value>
        /// The stop record video text.
        /// </value>
        public string StopRecordVideoText { get; set; } = "Stop Record Video";
        /// <summary>
        /// Gets or sets the status bar camera recording text.
        /// </summary>
        /// <value>
        /// The status bar camera recording text.
        /// </value>
        public string StatusBarCameraRecordingText { get; set; } = "Camera is recording video.";
        /// <summary>
        /// Gets or sets the status bar camera view mode text.
        /// </summary>
        /// <value>
        /// The status bar camera view mode text.
        /// </value>
        public string StatusBarCameraViewModeText { get; set; } = "Camera is view mode.";

        /// <summary>
        /// Gets or sets the video tool bar button.
        /// </summary>
        /// <value>
        /// The video tool bar button.
        /// </value>
        public ToolBarButton VideoToolBarButton
        {
            get { return tbVideo; }
            set { tbVideo = value; }
        }

        /// <summary>
        /// Gets or sets the photo tool bar button.
        /// </summary>
        /// <value>
        /// The photo tool bar button.
        /// </value>
        public ToolBarButton PhotoToolBarButton
        {
            get { return tbPhoto; }
            set { tbPhoto = value; }
        }

        /// <summary>
        /// Gets or sets the cancel tool bar button.
        /// </summary>
        /// <value>
        /// The cancel tool bar button.
        /// </value>
        public ToolBarButton CancelToolBarButton
        {
            get { return tbCancel; }
            set { tbCancel = value; }
        }

        /// <summary>
        /// Gets or sets the get from camera tool bar button.
        /// </summary>
        /// <value>
        /// The get from camera tool bar button.
        /// </value>
        public ToolBarButton GetFromCameraToolBarButton
        {
            get { return tbGetFromCamera; }
            set { tbGetFromCamera = value; }
        }

        /// <summary>
        /// Gets or sets the facing tool bar control.
        /// </summary>
        /// <value>
        /// The facing tool bar control.
        /// </value>
        public ToolBarControl FacingToolBarControl
        {
            get { return tbFacing; }
            set { tbFacing = value; }
        }

        /// <summary>
        /// Gets or sets the resolution tool bar control.
        /// </summary>
        /// <value>
        /// The resolution tool bar control.
        /// </value>
        public ToolBarControl ResolutionToolBarControl
        {
            get { return tbResolution; }
            set { tbResolution = value; }
        }

        /// <summary>
        /// Gets or sets the audio tool bar control.
        /// </summary>
        /// <value>
        /// The audio tool bar control.
        /// </value>
        public ToolBarControl AudioToolBarControl
        {
            get { return tbAudio; }
            set { tbAudio = value; }
        }

        /// <summary>
        /// Gets or sets the maximum record time tool bar control.
        /// </summary>
        /// <value>
        /// The maximum record time tool bar control.
        /// </value>
        public ToolBarControl MaxRecordTimeToolBarControl
        {
            get { return tbMaxRecordTime; }
            set { tbMaxRecordTime = value; }
        }


        /// <summary>
        /// The m camera recording
        /// </summary>
        private readonly CameraCaptureLifecycle capture = new CameraCaptureLifecycle();
        private readonly TaskCompletionSource<bool> closed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly Stopwatch recordingClock = new Stopwatch();
        private TimeSpan recordDuration;
        private int cleanupDone;
        /// <summary>
        /// The m start record time
        /// </summary>
        // The elapsed recording time uses a monotonic clock.
        /// <summary>
        /// The is ok
        /// </summary>

        /// <summary>
        /// The tb photo fore color
        /// </summary>
        private System.Drawing.Color tbPhotoForeColor;
#pragma warning disable CS0169 // Il campo 'CameraForm.tbPhotoBackColor' non viene mai usato
        /// <summary>
        /// The tb photo back color
        /// </summary>
        private System.Drawing.Color tbPhotoBackColor;
#pragma warning restore CS0169 // Il campo 'CameraForm.tbPhotoBackColor' non viene mai usato
#pragma warning disable CS0649 // Non è possibile assegnare un valore diverso al campo 'CameraForm.tbVideoForeColor'. Il valore predefinito è
        /// <summary>
        /// The tb video fore color
        /// </summary>
        private System.Drawing.Color tbVideoForeColor;
#pragma warning restore CS0649 // Non è possibile assegnare un valore diverso al campo 'CameraForm.tbVideoForeColor'. Il valore predefinito è
        /// <summary>
        /// The tb video back color
        /// </summary>



        /// <summary>
        /// 
        /// </summary>
        public enum AcquiredObjectTypes : int
        {
            /// <summary>
            /// The null
            /// </summary>
            Null = 0,
            /// <summary>
            /// The image
            /// </summary>
            Image = 1,
            /// <summary>
            /// The video
            /// </summary>
            Video = 2
        }

        /// <summary>
        /// 
        /// </summary>
        public enum ObjectTypesToAcquire : int
        {
            /// <summary>
            /// The image
            /// </summary>
            Image = 1,
            /// <summary>
            /// The video
            /// </summary>
            Video = 2,
            /// <summary>
            /// The image or video
            /// </summary>
            ImageOrVideo = 3
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="CameraForm"/> class.
        /// </summary>
        public CameraForm()
        {
            InitializeComponent();
            FormClosed += CameraImagePreview_FormClosed;
            Camera.Error += Camera_Error;
        }

        /// <summary>
        /// Gets the image.
        /// </summary>
        private async void GetImage()
        {
            if (!capture.TryMove(CameraCaptureStage.Idle, CameraCaptureStage.TakingPhoto))
                return;

            System.Drawing.Image image = null;
            CameraCaptureFiles.Result saved = null;
            try
            {
                ManageToolBarControls(false);
                tbGetFromCamera.Enabled = false;
                var pending = Camera.GetImageAsync();
                if (await Task.WhenAny(pending, closed.Task) != pending)
                {
                    _ = ReleaseLateImageAsync(pending);
                    return;
                }

                image = await pending;
                if (capture.Stage != CameraCaptureStage.TakingPhoto)
                    return;
                saved = CameraCaptureFiles.SavePhoto(Application.MapPath(ApplicationTempPath), FileName, image);

                if (!capture.TryComplete(CameraCaptureStage.TakingPhoto, () =>
                {
                    PublishCapture(saved, AcquiredObjectTypes.Image, "image/jpeg");
                    CameraImage = image;
                }))
                    return;

                // Caller owns the successfully returned image and file.
                saved = null;
                image = null;
            }
            catch (Exception ex)
            {
                FailCapture(ex);
                return;
            }
            finally
            {
                image?.Dispose();
                if (saved != null) CameraCaptureFiles.DeleteOwned(saved.Path);
            }

            Close();
        }

        private static async Task ReleaseLateImageAsync(Task<System.Drawing.Image> pending)
        {
            try { (await pending.ConfigureAwait(false))?.Dispose(); }
            catch (Exception ex) { Trace.TraceWarning("Camera late image failed: " + ex.GetType().Name); }
        }

        private void StarRecordingVideo()
        {
            if (!CameraCaptureLifecycle.TryRecordDuration(txt_MaxRecordTime.Text, out var duration))
            {
                MessageBox.Show("Recording time must be between 1 and 60 minutes.", Text);
                return;
            }
            if (!capture.TryMove(CameraCaptureStage.Idle, CameraCaptureStage.Recording))
                return;

            try
            {
                recordDuration = duration;
                ManageToolBarControls(false);
                tbGetFromCamera.Enabled = true;
                tbGetFromCamera.Text = StopRecordVideoText;
                StatusBar.Text = StatusBarCameraRecordingText;
                Camera.FacingMode = (Wisej.Web.Ext.Camera.Camera.VideoFacingMode)cmbFacing.SelectedIndex;
                SetCameraResolution();
                Camera.Audio = chkAudio.Checked;
                Camera.Visible = true;
                // Request ONE completed WebM recording, not intermediate uploads.
                Camera.StartRecording("video/webm", updateInterval: 0);
                recordingClock.Restart();
                Timer.Enabled = true;
                Timer.Start();
            }
            catch (Exception ex) { FailCapture(ex); }
        }

        private void StopRecordingVideo()
        {
            if (!capture.TryMove(CameraCaptureStage.Recording, CameraCaptureStage.AwaitingUpload))
                return;
            try
            {
                Timer.Stop();
                Timer.Enabled = false;
                recordingClock.Stop();
                tbGetFromCamera.Enabled = false;
                StatusBar.Text = "Waiting for recording upload.";
                // Keep the camera/audio active until the final upload arrives.
                Camera.StopRecording();
            }
            catch (Exception ex) { FailCapture(ex); }
        }

        private void PublishCapture(CameraCaptureFiles.Result saved, AcquiredObjectTypes type, string mime)
        {
            FileName = saved.FileName;
            RealFileName = saved.Path;
            ContentType = mime;
            ContentLenght = saved.Length;
            VideoSourceURL = type == AcquiredObjectTypes.Video
                ? ApplicationTempPath.TrimEnd('/', '\\') + "/" + Uri.EscapeDataString(saved.FileName) : "";
            AcquiredObjectType = type;
        }

        /// <summary>
        /// Handles the Load event of the CameraImagePreview control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        private void CameraImagePreview_Load(object sender, EventArgs e)
        {
            Camera.Width = Width - Camera.Left * 2;
            txt_MaxRecordTime.Text = MaxRecordTime.ToString();
            tbFacing.Control = cmbFacing;
            tbResolution.Control = cmbResolution;
            tbAudio.Control = chkAudio;
            tbMaxRecordTime.Control = txt_MaxRecordTime;
            tbPhotoForeColor = tbPhoto.ForeColor;
            tbVideoForeColor = tbVideo.ForeColor;
            switch (ObjectTypeToAcquire)
            {
                case ObjectTypesToAcquire.Video:
                    {
                        tbVideo.Visible = true;
                        tbPhoto.Visible = false;
                        tbVideo.PerformClick();
                        break;
                    }

                case ObjectTypesToAcquire.Image:
                    {
                        tbVideo.Visible = false;
                        tbPhoto.Visible = true;
                        tbPhoto.PerformClick();
                        break;
                    }

                case ObjectTypesToAcquire.ImageOrVideo:
                    {
                        tbVideo.Visible = true;
                        tbPhoto.Visible = true;
                        tbPhoto.PerformClick();
                        break;
                    }

                default:
                    {
                        Close();
                        break;
                    }
            }

            Camera.ObjectFit = ObjectFit.Contain;
            string x = Camera.WidthCapture.ToString() + "x" + Camera.HeightCapture.ToString();
            if (cmbResolution.Items.Contains(x) == false)
            {
                cmbResolution.Items.Add(x);
            }

            cmbResolution.SelectedIndex = cmbResolution.Items.IndexOf(x);
            cmbFacing.SelectedIndex = 1;
        }

        /// <summary>
        /// Handles the SelectedIndexChanged event of the cmbFacing control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        private void cmbFacing_SelectedIndexChanged(object sender, EventArgs e)
        {
            Camera.FacingMode = (Wisej.Web.Ext.Camera.Camera.VideoFacingMode)cmbFacing.SelectedIndex;
        }

        /// <summary>
        /// Handles the SelectedIndexChanged event of the cmbResolution control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        private void cmbResolution_SelectedIndexChanged(object sender, EventArgs e)
        {
            SetCamera();
        }

        /// <summary>
        /// Sets the camera resolution.
        /// </summary>
        private void SetCameraResolution()
        {
            string[] res;
            string Item = Convert.ToString(cmbResolution.SelectedItem);
            if (!string.IsNullOrEmpty(Item))
            {
                res = Item.Split('x');
                Camera.HeightCapture = Convert.ToInt16(res[1]);
                Camera.WidthCapture = Convert.ToInt16(res[0]);
            }
        }

        /// <summary>
        /// Sets the camera.
        /// </summary>
        /// <param name="audio">if set to <c>true</c> [audio].</param>
        private void SetCamera(bool audio = false)
        {
            string[] res;
            string Item = Convert.ToString(cmbResolution.SelectedItem);
            if (!string.IsNullOrEmpty(Item))
            {
                res = Item.Split('x');
                Camera.HeightCapture = Convert.ToInt16(res[1]);
                Camera.WidthCapture = Convert.ToInt16(res[0]);
                Camera.FacingMode = (Wisej.Web.Ext.Camera.Camera.VideoFacingMode)cmbFacing.SelectedIndex;
                Camera.Audio = audio;
            }
        }

        /// <summary>
        /// Manages the tool bar controls.
        /// </summary>
        /// <param name="Enabled">if set to <c>true</c> [enabled].</param>
        private void ManageToolBarControls(bool Enabled)
        {
            tbAudio.Enabled = Enabled;
            tbFacing.Enabled = Enabled;
            tbPhoto.Enabled = Enabled;
            tbVideo.Enabled = Enabled;
            tbResolution.Enabled = Enabled;
            tbMaxRecordTime.Enabled = Enabled;
            // Cancel remains available while capture or upload is pending.
            tbClose.Enabled = true;
            if (tbCancel != null) tbCancel.Enabled = true;
        }

        /// <summary>
        /// Handles the Click event of the tbGetFromCamera control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        private void tbGetFromCamera_Click(object sender, EventArgs e)
        {
            ManageGetFromCameraClick();
        }

        /// <summary>
        /// Manages the get from camera click.
        /// </summary>
        private void ManageGetFromCameraClick()
        {
            if (capture.Stage == CameraCaptureStage.Recording)
            {
                StopRecordingVideo();
                return;
            }
            if (capture.Stage != CameraCaptureStage.Idle)
                return;
            if (tbPhoto.Pushed && ObjectTypeToAcquire != ObjectTypesToAcquire.Video)
                GetImage();
            else if (tbVideo.Pushed && ObjectTypeToAcquire != ObjectTypesToAcquire.Image)
                StarRecordingVideo();
        }

        /// <summary>
        /// Handles the Click event of the tbPhoto control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        private void tbPhoto_Click(object sender, EventArgs e)
        {
            ManagePhotoClick();
        }

        /// <summary>
        /// Manages the photo click.
        /// </summary>
        private void ManagePhotoClick()
        {
            if (capture.Stage != CameraCaptureStage.Idle || ObjectTypeToAcquire == ObjectTypesToAcquire.Video) return;
            tbGetFromCamera.Text = TakePhotoText;
            tbPhoto.Pushed = true;
            tbVideo.Pushed = false;
            tbPhoto.ForeColor = System.Drawing.SystemColors.ActiveCaption;
            tbVideo.ForeColor = tbVideoForeColor;
            tbAudio.Visible = false;
            tbMaxRecordTime.Visible = false;
            Camera.FacingMode = (Wisej.Web.Ext.Camera.Camera.VideoFacingMode)cmbFacing.SelectedIndex;
            Camera.Audio = false;
            SetCameraResolution();
            Camera.Visible = true;
        }

        /// <summary>
        /// Handles the Click event of the tbVideo control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        private void tbVideo_Click(object sender, EventArgs e)
        {
            ManageVideoClick();
        }

        /// <summary>
        /// Manages the video click.
        /// </summary>
        private void ManageVideoClick()
        {
            if (capture.Stage != CameraCaptureStage.Idle || ObjectTypeToAcquire == ObjectTypesToAcquire.Image) return;
            Camera.FacingMode = (Wisej.Web.Ext.Camera.Camera.VideoFacingMode)cmbFacing.SelectedIndex;
            Camera.Audio = chkAudio.Checked;
            SetCameraResolution();

            Camera.Visible = true;
            tbAudio.Visible = true;
            tbMaxRecordTime.Visible = true;
            tbPhoto.Pushed = false;
            tbVideo.Pushed = true;
            tbVideo.ForeColor = System.Drawing.SystemColors.ActiveCaption;
            tbPhoto.ForeColor = tbPhotoForeColor;
            tbGetFromCamera.Text = StartRecordVideoText;
        }

        /// <summary>
        /// Handles the FormClosed event of the CameraImagePreview control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="FormClosedEventArgs"/> instance containing the event data.</param>
        private void CameraImagePreview_FormClosed(object sender, FormClosedEventArgs e)
        {
            CleanupCapture();
        }

        private void CleanupCapture()
        {
            if (Interlocked.Exchange(ref cleanupDone, 1) != 0)
                return;

            var previous = capture.Close();
            closed.TrySetResult(true);
            // Do not dispose or delete data transferred to the caller.
            if (previous != CameraCaptureStage.Completed)
            {
                AcquiredObjectType = AcquiredObjectTypes.Null;
                RealFileName = "";
                ContentLenght = 0;
                VideoSourceURL = "";
                CameraImage = null;
            }

            try { Timer?.Stop(); }
            catch (Exception ex) { Trace.TraceWarning("Camera timer cleanup failed: " + ex.GetType().Name); }
            recordingClock.Stop();
            try
            {
                if (previous == CameraCaptureStage.Recording)
                    Camera.StopRecording();
                Camera.Audio = false;
                Camera.Visible = false;
            }
            catch (Exception ex) { Trace.TraceWarning("Camera cleanup failed: " + ex.GetType().Name); }
            // Base Form.Dispose owns the camera control and other child controls.
        }

        private void FailCapture(Exception ex)
        {
            Trace.TraceWarning("Camera capture failed: " + ex.GetType().Name);
            if (capture.Stage == CameraCaptureStage.Closed || capture.Stage == CameraCaptureStage.Completed)
                return;
            CleanupCapture();
            MessageBox.Show("Unable to acquire the camera media.", Text);
            Close();
        }

        private void Camera_Error(object sender, Wisej.Web.Ext.Camera.CameraErrorEventArgs e)
        {
            FailCapture(new InvalidOperationException("Camera reported an error."));
        }

        private void Camera_Uploaded(object sender, UploadedEventArgs e)
        {
            // Unexpected, duplicate or late uploads are never accepted.
            if (!capture.TryMove(CameraCaptureStage.AwaitingUpload, CameraCaptureStage.SavingVideo))
                return;
            CameraCaptureFiles.Result saved = null;
            try
            {
                if (e.Files == null || e.Files.Count != 1)
                    throw new System.IO.InvalidDataException("Expected one completed camera recording.");
                var file = e.Files[0];
                // Wisej owns the upload stream; consume it before the event returns.
                saved = CameraCaptureFiles.SaveVideo(Application.MapPath(ApplicationTempPath),
                    FileName, file.InputStream, file.ContentType, file.ContentLength);
                if (!capture.TryComplete(CameraCaptureStage.SavingVideo, () =>
                    PublishCapture(saved, AcquiredObjectTypes.Video, "video/webm")))
                    return;
                saved = null;
            }
            catch (Exception ex)
            {
                FailCapture(ex);
                return;
            }
            finally
            {
                if (saved != null) CameraCaptureFiles.DeleteOwned(saved.Path);
            }
            Close();
        }

        private void UpdateRecordingTime()
        {
            if (capture.Stage != CameraCaptureStage.Recording)
                return;
            var elapsed = recordingClock.Elapsed;
            StatusBar.Text = "Recording Time " + elapsed.ToString(@"hh\:mm\:ss");
            if (elapsed >= recordDuration)
                StopRecordingVideo();
        }

        /// <summary>
        /// Handles the CheckedChanged event of the chkAudio control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        private void chkAudio_CheckedChanged(object sender, EventArgs e)
        {
            Camera.Audio = chkAudio.Checked;
        }

        /// <summary>
        /// Handles the Tick event of the Timer control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        private void Timer_Tick(object sender, EventArgs e)
        {
            UpdateRecordingTime();
        }

        /// <summary>
        /// Handles the Click event of the tbClose control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        private void tbClose_Click(object sender, EventArgs e)
        {
            CleanupCapture();
            Close();
        }
    }
}