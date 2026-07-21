using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace YtmusicFloatingPlayer
{
    internal static class Program
    {
        [STAThread]
        private static void Main()
        {
            DpiAwareness.Enable();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new FloatingPlayerForm());
        }
    }

    internal sealed class FloatingPlayerForm : Form
    {
        private const int Port = 41587;
        private readonly object commandLock = new object();
        private readonly JavaScriptSerializer serializer = new JavaScriptSerializer();
        private readonly string logPath;
        private readonly string commandSessionId = Guid.NewGuid().ToString("N");

        private TcpListener listener;
        private Thread serverThread;
        private volatile bool running;
        private bool layoutReady;
        private bool applyingLayoutScale;
        private float currentLayoutScale = 1.0f;
        private int commandId;
        private string command = "";
        private string commandIssuedAt = "";
        private string lastArtwork = "";
        private string playbackStatusText = "Paused or idle";
        private string volumeFeedbackText = "";
        private string pendingVolumeCommand = "";
        private DateTime volumeFeedbackUntilUtc = DateTime.MinValue;
        private DateTime pendingVolumeSentAtUtc = DateTime.MinValue;
        private DateTime pendingVolumeDeliveredAtUtc = DateTime.MinValue;
        private DateTime lastVolumeResultAtUtc = DateTime.MinValue;
        private int pendingVolumeCommandId;
        private int deliveredVolumeCommandId;

        private TableLayoutPanel rootLayout;
        private TableLayoutPanel rightLayout;
        private TableLayoutPanel footerLayout;
        private FlowLayoutPanel controlsLayout;
        private Panel artworkPanel;
        private PictureBox artworkBox;
        private Label fallbackLabel;
        private Label titleLabel;
        private Label artistLabel;
        private Label nextTrackLabel;
        private Label statusLabel;
        private Label updatedLabel;
        private Label volumeCaptionLabel;
        private Label volumeValueLabel;
        private PlayerButton previousButton;
        private PlayerButton playPauseButton;
        private PlayerButton nextButton;
        private VolumeSlider volumeSlider;
        private TableLayoutPanel volumeLayout;
        private Icon appIcon;
        private bool updatingVolumeFromState;
        private System.Windows.Forms.Timer feedbackTimer;
        private System.Windows.Forms.Timer volumeCommandTimer;
        private System.Windows.Forms.Timer volumeCommitTimer;
        private int pendingVolumeValue = -1;
        private int pendingCommittedVolumeValue = -1;
        private int lastSentVolumeValue = -1;
        private DateTime suppressVolumeStateUntilUtc = DateTime.MinValue;

        public FloatingPlayerForm()
        {
            logPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "floating-player.log");
            appIcon = AppIconFactory.Create();
            Icon = appIcon;
            BuildUi();
            StartFeedbackTimer();
            StartVolumeCommandTimer();
            StartVolumeCommitTimer();
            StartServer();
        }

        private void BuildUi()
        {
            Text = "YouTube Music Floating Player";
            ClientSize = new Size(500, 182);
            MinimumSize = new Size(470, 174);
            StartPosition = FormStartPosition.CenterScreen;
            TopMost = true;
            ShowInTaskbar = true;
            BackColor = Color.FromArgb(31, 34, 39);
            ForeColor = Color.White;
            FormBorderStyle = FormBorderStyle.None;
            AutoScaleMode = AutoScaleMode.None;
            Font = new Font("Segoe UI", 9.0f, FontStyle.Regular, GraphicsUnit.Point);
            DoubleBuffered = true;

            var menu = new ContextMenuStrip();
            var topMostItem = new ToolStripMenuItem("Always on top");
            topMostItem.Checked = true;
            topMostItem.CheckOnClick = true;
            topMostItem.CheckedChanged += delegate { TopMost = topMostItem.Checked; };
            var closeItem = new ToolStripMenuItem("Close");
            closeItem.Click += delegate { Close(); };
            menu.Items.Add(topMostItem);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(closeItem);
            ContextMenuStrip = menu;

            rootLayout = new TableLayoutPanel();
            rootLayout.Dock = DockStyle.Fill;
            rootLayout.Padding = new Padding(12);
            rootLayout.ColumnCount = 2;
            rootLayout.RowCount = 1;
            rootLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 98));
            rootLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

            artworkPanel = new Panel();
            artworkPanel.Width = 84;
            artworkPanel.Height = 84;
            artworkPanel.BackColor = Color.FromArgb(42, 46, 53);
            artworkPanel.Margin = new Padding(0, 0, 12, 0);

            artworkBox = new PictureBox();
            artworkBox.Dock = DockStyle.Fill;
            artworkBox.SizeMode = PictureBoxSizeMode.Zoom;

            fallbackLabel = new Label();
            fallbackLabel.Dock = DockStyle.Fill;
            fallbackLabel.Text = "YTM";
            fallbackLabel.TextAlign = ContentAlignment.MiddleCenter;
            fallbackLabel.ForeColor = Color.FromArgb(215, 215, 215);
            fallbackLabel.Font = new Font("Segoe UI", 16, FontStyle.Bold, GraphicsUnit.Point);

            artworkPanel.Controls.Add(fallbackLabel);
            artworkPanel.Controls.Add(artworkBox);
            artworkBox.BringToFront();

            rightLayout = new TableLayoutPanel();
            rightLayout.Dock = DockStyle.Fill;
            rightLayout.RowCount = 6;
            rightLayout.ColumnCount = 1;
            rightLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 25));
            rightLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 20));
            rightLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 20));
            rightLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
            rightLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 31));
            rightLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));

            titleLabel = MakeLabel("Waiting for YouTube Music", 10.5f, FontStyle.Bold, Color.White);
            artistLabel = MakeLabel("Start playback in Chrome or the PWA", 8.8f, FontStyle.Regular, Color.FromArgb(185, 190, 199));
            nextTrackLabel = MakeLabel("Next: -", 8.3f, FontStyle.Regular, Color.FromArgb(154, 164, 178));

            controlsLayout = new FlowLayoutPanel();
            controlsLayout.Dock = DockStyle.Fill;
            controlsLayout.FlowDirection = FlowDirection.LeftToRight;
            controlsLayout.WrapContents = false;
            controlsLayout.Margin = new Padding(0, 3, 0, 0);

            previousButton = MakeButton("Prev");
            playPauseButton = MakeButton("Play");
            playPauseButton.BackColor = Color.FromArgb(185, 28, 28);
            nextButton = MakeButton("Next");

            previousButton.Click += delegate { SetCommand("previous"); };
            playPauseButton.Click += delegate { SetCommand("playpause"); };
            nextButton.Click += delegate { SetCommand("next"); };

            controlsLayout.Controls.Add(previousButton);
            controlsLayout.Controls.Add(playPauseButton);
            controlsLayout.Controls.Add(nextButton);

            volumeLayout = new TableLayoutPanel();
            volumeLayout.Dock = DockStyle.Fill;
            volumeLayout.Margin = new Padding(0, 1, 0, 0);
            volumeLayout.Padding = new Padding(0);
            volumeLayout.ColumnCount = 3;
            volumeLayout.RowCount = 1;
            volumeLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 34));
            volumeLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            volumeLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 44));

            volumeCaptionLabel = MakeLabel("Vol", 8.0f, FontStyle.Regular, Color.FromArgb(154, 164, 178));
            volumeValueLabel = MakeLabel("100%", 8.0f, FontStyle.Regular, Color.FromArgb(185, 190, 199));
            volumeValueLabel.TextAlign = ContentAlignment.MiddleRight;
            volumeSlider = new VolumeSlider();
            volumeSlider.Dock = DockStyle.Fill;
            volumeSlider.Margin = new Padding(3, 0, 7, 0);
            volumeSlider.Value = 100;
            volumeSlider.ValueChanged += delegate
            {
                int volume = volumeSlider.Value;
                volumeValueLabel.Text = volume + "%";
                if (!updatingVolumeFromState)
                {
                    QueueVolumePreviewCommand(volume);
                }
            };
            volumeSlider.ValueCommitted += delegate
            {
                int volume = volumeSlider.Value;
                if (!updatingVolumeFromState)
                {
                    QueueVolumeCommitCommand(volume);
                }
            };

            volumeLayout.Controls.Add(volumeCaptionLabel, 0, 0);
            volumeLayout.Controls.Add(volumeSlider, 1, 0);
            volumeLayout.Controls.Add(volumeValueLabel, 2, 0);

            footerLayout = new TableLayoutPanel();
            footerLayout.Dock = DockStyle.Fill;
            footerLayout.ColumnCount = 2;
            footerLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            footerLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 112));

            statusLabel = MakeLabel("Paused or idle", 8.0f, FontStyle.Regular, Color.FromArgb(142, 150, 163));
            updatedLabel = MakeLabel("Updated --:--:--", 8.0f, FontStyle.Regular, Color.FromArgb(113, 121, 134));
            updatedLabel.TextAlign = ContentAlignment.MiddleRight;

            footerLayout.Controls.Add(statusLabel, 0, 0);
            footerLayout.Controls.Add(updatedLabel, 1, 0);

            rightLayout.Controls.Add(titleLabel, 0, 0);
            rightLayout.Controls.Add(artistLabel, 0, 1);
            rightLayout.Controls.Add(nextTrackLabel, 0, 2);
            rightLayout.Controls.Add(controlsLayout, 0, 3);
            rightLayout.Controls.Add(volumeLayout, 0, 4);
            rightLayout.Controls.Add(footerLayout, 0, 5);

            rootLayout.Controls.Add(artworkPanel, 0, 0);
            rootLayout.Controls.Add(rightLayout, 1, 0);
            Controls.Add(rootLayout);

            EnableWindowDrag(rootLayout, artworkPanel, artworkBox, fallbackLabel, rightLayout, titleLabel, artistLabel, nextTrackLabel, footerLayout, statusLabel, updatedLabel);
            layoutReady = true;
        }

        private static Label MakeLabel(string text, float size, FontStyle style, Color color)
        {
            return new Label
            {
                Text = text,
                Dock = DockStyle.Fill,
                AutoEllipsis = true,
                TextAlign = ContentAlignment.MiddleLeft,
                Font = new Font("Segoe UI", size, style, GraphicsUnit.Point),
                ForeColor = color
            };
        }

        private static PlayerButton MakeButton(string text)
        {
            return new PlayerButton
            {
                Text = text,
                Width = 64,
                Height = 28,
                Margin = new Padding(0, 0, 7, 0),
                BackColor = Color.FromArgb(58, 61, 66),
                ForeColor = Color.White,
                Font = new Font("Segoe UI", 8.6f, FontStyle.Regular, GraphicsUnit.Point)
            };
        }

        private void StartServer()
        {
            try
            {
                running = true;
                listener = new TcpListener(IPAddress.Parse("127.0.0.1"), Port);
                listener.Start();

                serverThread = new Thread(ServerLoop);
                serverThread.IsBackground = true;
                serverThread.Start();

                Log("Started on port " + Port);
            }
            catch (Exception ex)
            {
                running = false;
                Log("Failed to start server: " + ex);
                MessageBox.Show(
                    "Floating player could not start local bridge on port " + Port + "." + Environment.NewLine + ex.Message,
                    "YouTube Music Floating Player",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
            }
        }

        private void ServerLoop()
        {
            while (running)
            {
                TcpClient client = null;
                try
                {
                    client = listener.AcceptTcpClient();
                    client.ReceiveTimeout = 3000;
                    client.SendTimeout = 3000;
                    HandleClient(client);
                }
                catch (SocketException)
                {
                    if (running)
                    {
                        Log("Socket error while accepting client");
                    }
                }
                catch (Exception ex)
                {
                    Log("Server error: " + ex.Message);
                }
                finally
                {
                    if (client != null)
                    {
                        client.Close();
                    }
                }
            }
        }

        private void HandleClient(TcpClient client)
        {
            NetworkStream stream = client.GetStream();
            BridgeRequest request = ReadRequest(stream);

            if (request.Method == "OPTIONS")
            {
                WriteResponse(stream, 204, "", "text/plain");
                return;
            }

            if (request.Method == "GET" && request.Path == "/health")
            {
                WriteResponse(stream, 200, "{\"ok\":true}", "application/json");
                return;
            }

            if (request.Method == "POST" && request.Path == "/state")
            {
                Dictionary<string, object> state = serializer.Deserialize<Dictionary<string, object>>(request.Body);
                BeginInvoke((MethodInvoker)delegate { UpdateState(state); });
                WriteResponse(stream, 200, "{\"ok\":true}", "application/json");
                return;
            }

            if (request.Method == "GET" && request.Path == "/commands")
            {
                int lastId = ParseInt(GetQueryValue(request.Query, "lastId"));
                int id;
                string value;
                string issuedAt;

                lock (commandLock)
                {
                    if (lastId > commandId && !String.IsNullOrWhiteSpace(command) && lastId < Int32.MaxValue)
                    {
                        commandId = lastId + 1;
                        commandIssuedAt = DateTime.UtcNow.ToString("o");
                    }

                    id = commandId;
                    value = command;
                    issuedAt = commandIssuedAt;
                }

                if (id > lastId && !String.IsNullOrWhiteSpace(value))
                {
                    var payload = new Dictionary<string, object>();
                    payload["sessionId"] = commandSessionId;
                    payload["id"] = id;
                    payload["command"] = value;
                    payload["issuedAt"] = issuedAt;
                    MarkCommandDelivered(id, value);
                    WriteResponse(stream, 200, serializer.Serialize(payload), "application/json");
                }
                else
                {
                    var payload = new Dictionary<string, object>();
                    payload["sessionId"] = commandSessionId;
                    payload["id"] = 0;
                    payload["command"] = null;
                    WriteResponse(stream, 200, serializer.Serialize(payload), "application/json");
                }
                return;
            }

            WriteResponse(stream, 404, "{\"ok\":false,\"error\":\"not_found\"}", "application/json");
        }

        private void MarkCommandDelivered(int id, string value)
        {
            if (!IsVolumeCommand(value) || !IsHandleCreated)
            {
                return;
            }

            try
            {
                BeginInvoke((MethodInvoker)delegate
                {
                    deliveredVolumeCommandId = Math.Max(deliveredVolumeCommandId, id);
                    pendingVolumeDeliveredAtUtc = DateTime.UtcNow;
                    SetVolumeFeedback("Volume " + GetVolumeCommandPercent(value) + "% delivered", 10000);
                });
            }
            catch
            {
            }
        }

        private BridgeRequest ReadRequest(NetworkStream stream)
        {
            var bytes = new List<byte>();
            var buffer = new byte[4096];
            int headerEnd = -1;

            while (headerEnd < 0 && bytes.Count < 65536)
            {
                int read = stream.Read(buffer, 0, buffer.Length);
                if (read <= 0)
                {
                    break;
                }

                for (int i = 0; i < read; i++)
                {
                    bytes.Add(buffer[i]);
                }

                headerEnd = FindHeaderEnd(bytes);
            }

            if (headerEnd < 0)
            {
                throw new InvalidOperationException("Malformed HTTP request");
            }

            byte[] data = bytes.ToArray();
            string headerText = Encoding.ASCII.GetString(data, 0, headerEnd);
            string[] lines = headerText.Split(new[] { "\r\n" }, StringSplitOptions.None);
            string[] requestParts = lines[0].Split(' ');
            if (requestParts.Length < 2)
            {
                throw new InvalidOperationException("Invalid request line");
            }

            var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 1; i < lines.Length; i++)
            {
                int colon = lines[i].IndexOf(':');
                if (colon > 0)
                {
                    headers[lines[i].Substring(0, colon).Trim()] = lines[i].Substring(colon + 1).Trim();
                }
            }

            int contentLength = 0;
            string contentLengthText;
            if (headers.TryGetValue("Content-Length", out contentLengthText))
            {
                Int32.TryParse(contentLengthText, out contentLength);
            }

            int bodyStart = headerEnd + 4;
            while (bytes.Count - bodyStart < contentLength)
            {
                int read = stream.Read(buffer, 0, buffer.Length);
                if (read <= 0)
                {
                    break;
                }

                for (int i = 0; i < read; i++)
                {
                    bytes.Add(buffer[i]);
                }
            }

            data = bytes.ToArray();
            string body = "";
            if (contentLength > 0)
            {
                body = Encoding.UTF8.GetString(data, bodyStart, contentLength);
            }

            string target = requestParts[1];
            string path = target;
            string query = "";
            int queryIndex = target.IndexOf('?');
            if (queryIndex >= 0)
            {
                path = target.Substring(0, queryIndex);
                query = target.Substring(queryIndex + 1);
            }

            return new BridgeRequest
            {
                Method = requestParts[0].ToUpperInvariant(),
                Path = path.ToLowerInvariant(),
                Query = query,
                Body = body
            };
        }

        private static int FindHeaderEnd(List<byte> bytes)
        {
            for (int i = 0; i <= bytes.Count - 4; i++)
            {
                if (bytes[i] == 13 && bytes[i + 1] == 10 && bytes[i + 2] == 13 && bytes[i + 3] == 10)
                {
                    return i;
                }
            }

            return -1;
        }

        private static void WriteResponse(NetworkStream stream, int statusCode, string body, string contentType)
        {
            string reason = statusCode == 200 ? "OK" :
                statusCode == 204 ? "No Content" :
                statusCode == 400 ? "Bad Request" :
                statusCode == 404 ? "Not Found" :
                statusCode == 500 ? "Internal Server Error" : "OK";

            byte[] bodyBytes = Encoding.UTF8.GetBytes(body ?? "");
            string header =
                "HTTP/1.1 " + statusCode + " " + reason + "\r\n" +
                "Access-Control-Allow-Origin: *\r\n" +
                "Access-Control-Allow-Headers: content-type\r\n" +
                "Access-Control-Allow-Methods: GET, POST, OPTIONS\r\n" +
                "Content-Type: " + contentType + "; charset=utf-8\r\n" +
                "Content-Length: " + bodyBytes.Length + "\r\n" +
                "Connection: close\r\n\r\n";

            byte[] headerBytes = Encoding.ASCII.GetBytes(header);
            stream.Write(headerBytes, 0, headerBytes.Length);
            if (bodyBytes.Length > 0)
            {
                stream.Write(bodyBytes, 0, bodyBytes.Length);
            }
            stream.Flush();
        }

        private void StartFeedbackTimer()
        {
            feedbackTimer = new System.Windows.Forms.Timer();
            feedbackTimer.Interval = 300;
            feedbackTimer.Tick += delegate { RefreshStatusLabel(); };
            feedbackTimer.Start();
        }

        private void StartVolumeCommandTimer()
        {
            volumeCommandTimer = new System.Windows.Forms.Timer();
            volumeCommandTimer.Interval = 300;
            volumeCommandTimer.Tick += delegate
            {
                if (pendingVolumeValue < 0)
                {
                    volumeCommandTimer.Stop();
                    return;
                }

                int volume = pendingVolumeValue;
                pendingVolumeValue = -1;
                SendVolumeCommand(volume);
            };
        }

        private void StartVolumeCommitTimer()
        {
            volumeCommitTimer = new System.Windows.Forms.Timer();
            volumeCommitTimer.Interval = 60;
            volumeCommitTimer.Tick += delegate
            {
                if (pendingCommittedVolumeValue < 0)
                {
                    volumeCommitTimer.Stop();
                    return;
                }

                int volume = pendingCommittedVolumeValue;
                pendingCommittedVolumeValue = -1;
                volumeCommitTimer.Stop();
                pendingVolumeValue = -1;
                SendVolumeCommand(volume);
            };
        }

        private void QueueVolumePreviewCommand(int volume)
        {
            pendingVolumeValue = ClampVolume(volume);
            suppressVolumeStateUntilUtc = DateTime.UtcNow.AddMilliseconds(1400);
            if (!volumeCommandTimer.Enabled)
            {
                volumeCommandTimer.Start();
            }
        }

        private void QueueVolumeCommitCommand(int volume)
        {
            pendingCommittedVolumeValue = ClampVolume(volume);
            suppressVolumeStateUntilUtc = DateTime.UtcNow.AddMilliseconds(1400);
            if (!volumeCommitTimer.Enabled)
            {
                volumeCommitTimer.Start();
            }
        }

        private void SendVolumeCommand(int volume)
        {
            volume = ClampVolume(volume);
            if (volume == lastSentVolumeValue)
            {
                return;
            }

            lastSentVolumeValue = volume;
            SetCommand("volume:" + volume);
        }

        private void SetVolumeFeedback(string text, int durationMs)
        {
            volumeFeedbackText = text;
            volumeFeedbackUntilUtc = DateTime.UtcNow.AddMilliseconds(durationMs);
            RefreshStatusLabel();
        }

        private void RefreshStatusLabel()
        {
            if (statusLabel == null)
            {
                return;
            }

            DateTime now = DateTime.UtcNow;
            string status = playbackStatusText;

            if (!String.IsNullOrWhiteSpace(volumeFeedbackText) && now <= volumeFeedbackUntilUtc)
            {
                status = volumeFeedbackText;
            }
            else if (pendingVolumeCommandId > 0 && deliveredVolumeCommandId < pendingVolumeCommandId)
            {
                if ((now - pendingVolumeSentAtUtc).TotalMilliseconds > 2200)
                {
                    status = "No ext poll";
                }
                else
                {
                    status = "Volume " + GetVolumeCommandPercent(pendingVolumeCommand) + "% waiting";
                }
            }
            else if (pendingVolumeCommandId > 0 && deliveredVolumeCommandId >= pendingVolumeCommandId)
            {
                if (lastVolumeResultAtUtc < pendingVolumeSentAtUtc && (now - pendingVolumeDeliveredAtUtc).TotalMilliseconds > 3500)
                {
                    status = "No page result";
                }
                else
                {
                    status = "Volume " + GetVolumeCommandPercent(pendingVolumeCommand) + "% delivered";
                }
            }

            statusLabel.Text = status;
        }

        private void UpdateState(Dictionary<string, object> state)
        {
            string title = GetStateString(state, "title", "Waiting for YouTube Music");
            string artist = GetStateString(state, "artist", "Start playback in Chrome or the PWA");
            string nextTitle = GetStateString(state, "nextTitle", "");
            string nextArtist = GetStateString(state, "nextArtist", "");
            string artwork = GetStateString(state, "artwork", "");
            string playbackState = GetStateString(state, "playbackState", "");
            int volume = GetStateInt(state, "volume", -1);
            bool isPlaying = GetStateBool(state, "isPlaying") || playbackState == "playing";
            bool hasVolumeCommand = HasStateValue(state, "volumeCommand");
            string volumeStatus = GetVolumeStatus(state);

            titleLabel.Text = title;
            artistLabel.Text = artist;
            nextTrackLabel.Text = FormatNextTrack(nextTitle, nextArtist);
            playbackStatusText = isPlaying ? "Playing" : "Paused or idle";
            if (hasVolumeCommand)
            {
                lastVolumeResultAtUtc = DateTime.UtcNow;
                pendingVolumeCommandId = 0;
                SetVolumeFeedback(String.IsNullOrWhiteSpace(volumeStatus) ? "Vol result" : volumeStatus, 9000);
            }
            RefreshStatusLabel();
            updatedLabel.Text = "Updated " + DateTime.Now.ToString("HH:mm:ss");
            playPauseButton.Text = isPlaying ? "Pause" : "Play";
            if (volume >= 0 && DateTime.UtcNow >= suppressVolumeStateUntilUtc)
            {
                UpdateVolume(volume);
            }

            if (artwork != lastArtwork)
            {
                lastArtwork = artwork;
                if (!String.IsNullOrWhiteSpace(artwork))
                {
                    try
                    {
                        fallbackLabel.Visible = false;
                        artworkBox.LoadAsync(artwork);
                    }
                    catch
                    {
                        artworkBox.Image = null;
                        fallbackLabel.Visible = true;
                    }
                }
                else
                {
                    artworkBox.Image = null;
                    fallbackLabel.Visible = true;
                }
            }
        }

        private void UpdateVolume(int volume)
        {
            volume = ClampVolume(volume);
            updatingVolumeFromState = true;
            try
            {
                volumeSlider.Value = volume;
                volumeValueLabel.Text = volume + "%";
            }
            finally
            {
                updatingVolumeFromState = false;
            }
        }

        private void SetCommand(string value)
        {
            lock (commandLock)
            {
                commandId++;
                command = value;
                commandIssuedAt = DateTime.UtcNow.ToString("o");

                if (IsVolumeCommand(value))
                {
                    pendingVolumeCommandId = commandId;
                    deliveredVolumeCommandId = 0;
                    pendingVolumeCommand = value;
                    pendingVolumeSentAtUtc = DateTime.UtcNow;
                    suppressVolumeStateUntilUtc = DateTime.UtcNow.AddMilliseconds(1400);
                    pendingVolumeDeliveredAtUtc = DateTime.MinValue;
                    lastVolumeResultAtUtc = DateTime.MinValue;
                    SetVolumeFeedback("Volume " + GetVolumeCommandPercent(value) + "% sent", 10000);
                }
            }
        }

        private static string FormatNextTrack(string title, string artist)
        {
            if (String.IsNullOrWhiteSpace(title))
            {
                return "Next: -";
            }

            if (String.IsNullOrWhiteSpace(artist))
            {
                return "Next: " + title.Trim();
            }

            return "Next: " + title.Trim() + " - " + artist.Trim();
        }

        private static string GetStateString(Dictionary<string, object> state, string key, string fallback)
        {
            object value;
            if (!state.TryGetValue(key, out value) || value == null)
            {
                return fallback;
            }

            string text = Convert.ToString(value);
            return String.IsNullOrWhiteSpace(text) ? fallback : text.Trim();
        }

        private static bool GetStateBool(Dictionary<string, object> state, string key)
        {
            object value;
            if (!state.TryGetValue(key, out value) || value == null)
            {
                return false;
            }

            if (value is bool)
            {
                return (bool)value;
            }

            bool result;
            return Boolean.TryParse(Convert.ToString(value), out result) && result;
        }

        private static bool HasStateValue(Dictionary<string, object> state, string key)
        {
            object value;
            return state.TryGetValue(key, out value) && value != null;
        }

        private static string GetVolumeStatus(Dictionary<string, object> state)
        {
            object commandValue;
            if (!state.TryGetValue("volumeCommand", out commandValue) || commandValue == null)
            {
                return "";
            }

            var command = commandValue as Dictionary<string, object>;
            if (command == null)
            {
                return "";
            }

            bool applied = GetStateBool(command, "applied");
            bool apiUpdated = GetStateBool(command, "apiUpdated");
            bool apiFound = GetStateBool(command, "apiFound");
            bool mediaUpdated = GetStateBool(command, "mediaUpdated");
            bool sliderUpdated = GetStateBool(command, "sliderUpdated");
            bool pageBridgeReady = GetStateBool(command, "pageBridgeReady");
            bool bridgeLoadFailed = GetStateBool(command, "bridgeLoadFailed");
            bool noPageResult = GetStateBool(command, "noPageResult");
            int mediaCount = GetStateInt(command, "mediaCount", 0);
            int requestedVolume = GetStateInt(command, "volume", -1);
            int readBack = GetStateInt(command, "readBack", -1);
            bool sliderFound = GetStateBool(command, "sliderFound");
            string bridge = GetStateString(command, "bridge", "");
            string volumeText = requestedVolume >= 0 ? Convert.ToString(requestedVolume) : "?";

            if (bridgeLoadFailed)
            {
                return "Reload ext/tab";
            }

            if (noPageResult)
            {
                return "Bridge no result";
            }

            if (requestedVolume >= 0 && readBack >= 0 && Math.Abs(requestedVolume - readBack) > 5)
            {
                return "Vol " + volumeText + "!=" + readBack;
            }

            if (applied && bridge == "page")
            {
                return "Vol " + volumeText + "% page";
            }

            if (applied && apiUpdated)
            {
                return "Vol " + volumeText + "% api";
            }

            if (applied && mediaUpdated)
            {
                return "Vol " + volumeText + "% media";
            }

            if (applied && sliderUpdated)
            {
                return "Vol " + volumeText + "% slider";
            }

            if (apiFound && !apiUpdated)
            {
                return "Vol API blocked";
            }

            if (applied && sliderFound)
            {
                return "Vol slider only";
            }

            if (pageBridgeReady)
            {
                return "Page bridge idle";
            }

            if (mediaCount > 0)
            {
                return "Media found";
            }

            return "Vol not linked";
        }

        private static int GetStateInt(Dictionary<string, object> state, string key, int fallback)
        {
            object value;
            if (!state.TryGetValue(key, out value) || value == null)
            {
                return fallback;
            }

            try
            {
                return Convert.ToInt32(value);
            }
            catch
            {
                int result;
                if (Int32.TryParse(Convert.ToString(value), out result))
                {
                    return result;
                }
            }

            return fallback;
        }

        private static int ClampVolume(int value)
        {
            return Math.Max(0, Math.Min(100, value));
        }

        private static bool IsVolumeCommand(string value)
        {
            return !String.IsNullOrWhiteSpace(value) && value.StartsWith("volume:", StringComparison.OrdinalIgnoreCase);
        }

        private static string GetVolumeCommandPercent(string value)
        {
            if (!IsVolumeCommand(value))
            {
                return "?";
            }

            int volume = ParseInt(value.Substring("volume:".Length));
            return Convert.ToString(ClampVolume(volume));
        }

        private static string GetQueryValue(string query, string key)
        {
            if (String.IsNullOrWhiteSpace(query))
            {
                return "";
            }

            string[] pairs = query.Split('&');
            for (int i = 0; i < pairs.Length; i++)
            {
                string[] parts = pairs[i].Split(new[] { '=' }, 2);
                if (parts.Length > 0 && Uri.UnescapeDataString(parts[0]) == key)
                {
                    return parts.Length > 1 ? Uri.UnescapeDataString(parts[1]) : "";
                }
            }

            return "";
        }

        private static int ParseInt(string value)
        {
            int result;
            return Int32.TryParse(value, out result) ? result : 0;
        }

        private void Log(string message)
        {
            try
            {
                File.AppendAllText(logPath, DateTime.Now.ToString("s") + " " + message + Environment.NewLine);
            }
            catch
            {
            }
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            running = false;
            if (listener != null)
            {
                listener.Stop();
            }
            if (feedbackTimer != null)
            {
                feedbackTimer.Stop();
                feedbackTimer.Dispose();
            }
            if (volumeCommandTimer != null)
            {
                volumeCommandTimer.Stop();
                volumeCommandTimer.Dispose();
            }
            if (volumeCommitTimer != null)
            {
                volumeCommitTimer.Stop();
                volumeCommitTimer.Dispose();
            }
            if (appIcon != null)
            {
                appIcon.Dispose();
            }
            base.OnFormClosed(e);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            ApplyScaleForCurrentDisplay();
            EnsureWindowWithinCurrentScreen();
        }

        protected override void OnLocationChanged(EventArgs e)
        {
            base.OnLocationChanged(e);
            ApplyScaleForCurrentDisplay();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            ApplyRoundedWindowRegion();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using (var pen = new Pen(Color.FromArgb(72, 78, 88)))
            {
                e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
            }
        }

        private void ApplyRoundedWindowRegion()
        {
            using (GraphicsPath path = RoundedRectangle(new Rectangle(0, 0, Width, Height), 10))
            {
                Region = new Region(path);
            }
        }

        private void ApplyScaleForCurrentDisplay()
        {
            if (!layoutReady || applyingLayoutScale || !IsHandleCreated)
            {
                return;
            }

            float scale = GetCurrentDisplayScale();
            if (Math.Abs(scale - currentLayoutScale) < 0.05f)
            {
                return;
            }

            applyingLayoutScale = true;
            SuspendLayout();
            rootLayout.SuspendLayout();
            rightLayout.SuspendLayout();
            controlsLayout.SuspendLayout();
            volumeLayout.SuspendLayout();
            footerLayout.SuspendLayout();

            try
            {
                currentLayoutScale = scale;
                ClientSize = ScaleSize(500, 182, scale);
                MinimumSize = ScaleSize(470, 174, scale);

                rootLayout.Padding = ScalePadding(12, scale);
                rootLayout.ColumnStyles[0].Width = ScaleInt(98, scale);

                artworkPanel.Width = ScaleInt(84, scale);
                artworkPanel.Height = ScaleInt(84, scale);
                artworkPanel.Margin = new Padding(0, 0, ScaleInt(12, scale), 0);

                int[] rowHeights = { 25, 20, 20, 34, 31, 28 };
                for (int index = 0; index < rowHeights.Length; index++)
                {
                    rightLayout.RowStyles[index].Height = ScaleInt(rowHeights[index], scale);
                }

                controlsLayout.Margin = new Padding(0, ScaleInt(3, scale), 0, 0);
                SetButtonSize(previousButton, scale);
                SetButtonSize(playPauseButton, scale);
                SetButtonSize(nextButton, scale);
                volumeLayout.Margin = new Padding(0, ScaleInt(1, scale), 0, 0);
                volumeLayout.ColumnStyles[0].Width = ScaleInt(34, scale);
                volumeLayout.ColumnStyles[2].Width = ScaleInt(44, scale);
                volumeSlider.Margin = new Padding(ScaleInt(3, scale), 0, ScaleInt(7, scale), 0);
                volumeSlider.Invalidate();

                footerLayout.ColumnStyles[1].Width = ScaleInt(112, scale);
            }
            finally
            {
                footerLayout.ResumeLayout(true);
                volumeLayout.ResumeLayout(true);
                controlsLayout.ResumeLayout(true);
                rightLayout.ResumeLayout(true);
                rootLayout.ResumeLayout(true);
                ResumeLayout(true);
                applyingLayoutScale = false;
                EnsureWindowWithinCurrentScreen();
            }
        }

        private void EnsureWindowWithinCurrentScreen()
        {
            if (!IsHandleCreated || WindowState != FormWindowState.Normal)
            {
                return;
            }

            Rectangle area = Screen.FromHandle(Handle).WorkingArea;
            int margin = 8;
            int left = Left;
            int top = Top;

            if (Right > area.Right - margin)
            {
                left = area.Right - Width - margin;
            }
            if (Bottom > area.Bottom - margin)
            {
                top = area.Bottom - Height - margin;
            }
            if (left < area.Left + margin)
            {
                left = area.Left + margin;
            }
            if (top < area.Top + margin)
            {
                top = area.Top + margin;
            }

            if (left != Left || top != Top)
            {
                Location = new Point(left, top);
            }
        }

        private float GetCurrentDisplayScale()
        {
            IntPtr monitor = MonitorFromWindow(Handle, 2);
            uint dpiX;
            uint dpiY;
            if (GetDpiForMonitor(monitor, 0, out dpiX, out dpiY) != 0 || dpiX == 0)
            {
                dpiX = 96;
            }

            float dpiScale = dpiX / 96.0f;
            Screen screen = Screen.FromHandle(Handle);
            float resolutionScale = dpiX <= 96 && screen.Bounds.Width >= 2400 ? 1.15f : 1.0f;
            return Math.Max(1.0f, Math.Min(1.65f, dpiScale * resolutionScale));
        }

        private static void SetButtonSize(PlayerButton button, float scale)
        {
            button.Width = ScaleInt(64, scale);
            button.Height = ScaleInt(28, scale);
            button.Margin = new Padding(0, 0, ScaleInt(7, scale), 0);
        }

        private static int ScaleInt(int value, float scale)
        {
            return Math.Max(1, (int)Math.Round(value * scale));
        }

        private static Padding ScalePadding(int value, float scale)
        {
            int scaled = ScaleInt(value, scale);
            return new Padding(scaled);
        }

        private static Size ScaleSize(int width, int height, float scale)
        {
            return new Size(ScaleInt(width, scale), ScaleInt(height, scale));
        }

        private void EnableWindowDrag(params Control[] controls)
        {
            foreach (Control control in controls)
            {
                control.MouseDown += DragWindow;
            }
        }

        private void DragWindow(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left)
            {
                return;
            }

            ReleaseCapture();
            SendMessage(Handle, 0xA1, new IntPtr(0x2), IntPtr.Zero);
        }

        private static GraphicsPath RoundedRectangle(Rectangle bounds, int radius)
        {
            int diameter = radius * 2;
            var path = new GraphicsPath();
            path.AddArc(bounds.Left, bounds.Top, diameter, diameter, 180, 90);
            path.AddArc(bounds.Right - diameter, bounds.Top, diameter, diameter, 270, 90);
            path.AddArc(bounds.Right - diameter, bounds.Bottom - diameter, diameter, diameter, 0, 90);
            path.AddArc(bounds.Left, bounds.Bottom - diameter, diameter, diameter, 90, 90);
            path.CloseFigure();
            return path;
        }

        [DllImport("user32.dll")]
        private static extern bool ReleaseCapture();

        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);

        [DllImport("shcore.dll")]
        private static extern int GetDpiForMonitor(IntPtr monitor, int dpiType, out uint dpiX, out uint dpiY);
    }

    internal sealed class BridgeRequest
    {
        public string Method;
        public string Path;
        public string Query;
        public string Body;
    }

    internal sealed class PlayerButton : Control
    {
        private bool hovered;
        private bool pressed;

        public PlayerButton()
        {
            SetStyle(
                ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.ResizeRedraw |
                ControlStyles.UserPaint,
                true);
            Cursor = Cursors.Hand;
        }

        protected override void OnTextChanged(EventArgs e)
        {
            base.OnTextChanged(e);
            Invalidate();
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            hovered = true;
            base.OnMouseEnter(e);
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            hovered = false;
            pressed = false;
            base.OnMouseLeave(e);
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                pressed = true;
                Invalidate();
            }
            base.OnMouseDown(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            pressed = false;
            base.OnMouseUp(e);
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;

            Color baseColor = BackColor;
            if (pressed)
            {
                baseColor = ShiftColor(baseColor, -24);
            }
            else if (hovered)
            {
                baseColor = ShiftColor(baseColor, 18);
            }

            using (GraphicsPath path = RoundedRectangle(new Rectangle(0, 0, Width - 1, Height - 1), 5))
            using (var brush = new SolidBrush(baseColor))
            using (var border = new Pen(Color.FromArgb(86, 92, 104)))
            {
                e.Graphics.FillPath(brush, path);
                e.Graphics.DrawPath(border, path);
            }

            TextRenderer.DrawText(
                e.Graphics,
                Text,
                Font,
                new Rectangle(2, 0, Width - 4, Height),
                ForeColor,
                TextFormatFlags.HorizontalCenter |
                TextFormatFlags.VerticalCenter |
                TextFormatFlags.EndEllipsis |
                TextFormatFlags.SingleLine |
                TextFormatFlags.NoPadding);
        }

        private static Color ShiftColor(Color color, int delta)
        {
            return Color.FromArgb(
                color.A,
                Clamp(color.R + delta),
                Clamp(color.G + delta),
                Clamp(color.B + delta));
        }

        private static int Clamp(int value)
        {
            return Math.Max(0, Math.Min(255, value));
        }

        private static GraphicsPath RoundedRectangle(Rectangle bounds, int radius)
        {
            int diameter = radius * 2;
            var path = new GraphicsPath();
            path.AddArc(bounds.Left, bounds.Top, diameter, diameter, 180, 90);
            path.AddArc(bounds.Right - diameter, bounds.Top, diameter, diameter, 270, 90);
            path.AddArc(bounds.Right - diameter, bounds.Bottom - diameter, diameter, diameter, 0, 90);
            path.AddArc(bounds.Left, bounds.Bottom - diameter, diameter, diameter, 90, 90);
            path.CloseFigure();
            return path;
        }
    }

    internal sealed class VolumeSlider : Control
    {
        private bool dragging;
        private bool hovered;
        private int value = 100;

        public event EventHandler ValueChanged;
        public event EventHandler ValueCommitted;

        public VolumeSlider()
        {
            SetStyle(
                ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.ResizeRedraw |
                ControlStyles.Selectable |
                ControlStyles.UserPaint,
                true);
            Cursor = Cursors.Hand;
            TabStop = true;
        }

        public int Value
        {
            get { return value; }
            set
            {
                int clamped = Clamp(value);
                if (this.value == clamped)
                {
                    return;
                }

                this.value = clamped;
                Invalidate();
                EventHandler handler = ValueChanged;
                if (handler != null)
                {
                    handler(this, EventArgs.Empty);
                }
            }
        }

        protected override bool IsInputKey(Keys keyData)
        {
            Keys key = keyData & Keys.KeyCode;
            return key == Keys.Left ||
                key == Keys.Right ||
                key == Keys.Up ||
                key == Keys.Down ||
                key == Keys.Home ||
                key == Keys.End ||
                base.IsInputKey(keyData);
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            hovered = true;
            base.OnMouseEnter(e);
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            hovered = false;
            if (!dragging)
            {
                Invalidate();
            }
            base.OnMouseLeave(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                Focus();
                dragging = true;
                Capture = true;
                SetValueFromPoint(e.X);
            }

            base.OnMouseDown(e);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (dragging)
            {
                SetValueFromPoint(e.X);
            }

            base.OnMouseMove(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                dragging = false;
                Capture = false;
                Invalidate();
                OnValueCommitted();
            }

            base.OnMouseUp(e);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            Value += e.Delta > 0 ? 5 : -5;
            OnValueCommitted();
            base.OnMouseWheel(e);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Left || e.KeyCode == Keys.Down)
            {
                Value -= 5;
                e.Handled = true;
                OnValueCommitted();
            }
            else if (e.KeyCode == Keys.Right || e.KeyCode == Keys.Up)
            {
                Value += 5;
                e.Handled = true;
                OnValueCommitted();
            }
            else if (e.KeyCode == Keys.Home)
            {
                Value = 0;
                e.Handled = true;
                OnValueCommitted();
            }
            else if (e.KeyCode == Keys.End)
            {
                Value = 100;
                e.Handled = true;
                OnValueCommitted();
            }

            base.OnKeyDown(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Color background = Parent == null ? Color.FromArgb(31, 34, 39) : Parent.BackColor;
            e.Graphics.Clear(background);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;

            Rectangle track = GetTrackRectangle();
            int fillWidth = (int)Math.Round(track.Width * (value / 100.0));
            Rectangle fill = new Rectangle(track.Left, track.Top, fillWidth, track.Height);
            int thumbX = track.Left + fillWidth;
            int thumbRadius = hovered || dragging || Focused ? 7 : 6;

            using (GraphicsPath trackPath = RoundedRectangle(track, track.Height / 2))
            using (var trackBrush = new SolidBrush(Color.FromArgb(67, 73, 83)))
            {
                e.Graphics.FillPath(trackBrush, trackPath);
            }

            if (fillWidth > 0)
            {
                using (GraphicsPath fillPath = RoundedRectangle(fill, fill.Height / 2))
                using (var fillBrush = new SolidBrush(Color.FromArgb(220, 38, 38)))
                {
                    e.Graphics.FillPath(fillBrush, fillPath);
                }
            }

            Rectangle thumb = new Rectangle(
                thumbX - thumbRadius,
                (Height / 2) - thumbRadius,
                thumbRadius * 2,
                thumbRadius * 2);

            using (var shadowBrush = new SolidBrush(Color.FromArgb(85, 0, 0, 0)))
            using (var thumbBrush = new SolidBrush(Color.FromArgb(248, 250, 252)))
            using (var borderPen = new Pen(Color.FromArgb(148, 163, 184)))
            {
                Rectangle shadow = new Rectangle(thumb.X, thumb.Y + 1, thumb.Width, thumb.Height);
                e.Graphics.FillEllipse(shadowBrush, shadow);
                e.Graphics.FillEllipse(thumbBrush, thumb);
                e.Graphics.DrawEllipse(borderPen, thumb);
            }

            if (Focused)
            {
                using (var focusPen = new Pen(Color.FromArgb(96, 165, 250)))
                {
                    focusPen.DashStyle = DashStyle.Dot;
                    e.Graphics.DrawRectangle(focusPen, 1, 1, Width - 3, Height - 3);
                }
            }
        }

        private Rectangle GetTrackRectangle()
        {
            int sidePadding = 8;
            int height = Math.Max(4, Math.Min(6, Height - 8));
            int top = Math.Max(0, (Height - height) / 2);
            int width = Math.Max(1, Width - (sidePadding * 2));
            return new Rectangle(sidePadding, top, width, height);
        }

        private void SetValueFromPoint(int x)
        {
            Rectangle track = GetTrackRectangle();
            double ratio = (x - track.Left) / (double)track.Width;
            Value = (int)Math.Round(ratio * 100.0);
        }

        private static int Clamp(int number)
        {
            return Math.Max(0, Math.Min(100, number));
        }

        private static GraphicsPath RoundedRectangle(Rectangle bounds, int radius)
        {
            if (bounds.Width <= 0 || bounds.Height <= 0)
            {
                return new GraphicsPath();
            }

            int diameter = Math.Min(radius * 2, Math.Min(bounds.Width, bounds.Height));
            var path = new GraphicsPath();
            if (diameter <= 1)
            {
                path.AddRectangle(bounds);
                path.CloseFigure();
                return path;
            }

            path.AddArc(bounds.Left, bounds.Top, diameter, diameter, 180, 90);
            path.AddArc(bounds.Right - diameter, bounds.Top, diameter, diameter, 270, 90);
            path.AddArc(bounds.Right - diameter, bounds.Bottom - diameter, diameter, diameter, 0, 90);
            path.AddArc(bounds.Left, bounds.Bottom - diameter, diameter, diameter, 90, 90);
            path.CloseFigure();
            return path;
        }

        private void OnValueCommitted()
        {
            EventHandler handler = ValueCommitted;
            if (handler != null)
            {
                handler(this, EventArgs.Empty);
            }
        }
    }

    internal static class DpiAwareness
    {
        private static readonly IntPtr DpiAwarenessContextPerMonitorAwareV2 = new IntPtr(-4);

        public static void Enable()
        {
            try
            {
                if (SetProcessDpiAwarenessContext(DpiAwarenessContextPerMonitorAwareV2))
                {
                    return;
                }
            }
            catch
            {
            }

            try
            {
                SetProcessDpiAwareness(2);
                return;
            }
            catch
            {
            }

            try
            {
                SetProcessDPIAware();
            }
            catch
            {
            }
        }

        [DllImport("user32.dll")]
        private static extern bool SetProcessDpiAwarenessContext(IntPtr dpiContext);

        [DllImport("shcore.dll")]
        private static extern int SetProcessDpiAwareness(int value);

        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();
    }

    internal static class AppIconFactory
    {
        public static Icon Create()
        {
            using (var bitmap = new Bitmap(64, 64))
            using (Graphics graphics = Graphics.FromImage(bitmap))
            {
                graphics.Clear(Color.Transparent);
                graphics.SmoothingMode = SmoothingMode.AntiAlias;
                graphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;

                using (GraphicsPath background = RoundedRectangle(new Rectangle(2, 2, 60, 60), 14))
                using (var backgroundBrush = new SolidBrush(Color.FromArgb(31, 34, 39)))
                {
                    graphics.FillPath(backgroundBrush, background);
                }

                using (var redBrush = new SolidBrush(Color.FromArgb(220, 38, 38)))
                {
                    graphics.FillEllipse(redBrush, 10, 13, 40, 38);
                }

                using (var playBrush = new SolidBrush(Color.White))
                {
                    graphics.FillPolygon(playBrush, new[]
                    {
                        new PointF(26, 23),
                        new PointF(26, 41),
                        new PointF(41, 32)
                    });
                }

                using (var badgeBrush = new SolidBrush(Color.FromArgb(35, 118, 255)))
                {
                    graphics.FillEllipse(badgeBrush, 37, 37, 22, 22);
                }

                using (var badgeFont = new Font("Segoe UI", 12, FontStyle.Bold, GraphicsUnit.Point))
                using (var textBrush = new SolidBrush(Color.White))
                using (var format = new StringFormat())
                {
                    format.Alignment = StringAlignment.Center;
                    format.LineAlignment = StringAlignment.Center;
                    graphics.DrawString("C", badgeFont, textBrush, new RectangleF(37, 37, 22, 21), format);
                }

                IntPtr handle = bitmap.GetHicon();
                try
                {
                    return (Icon)Icon.FromHandle(handle).Clone();
                }
                finally
                {
                    DestroyIcon(handle);
                }
            }
        }

        private static GraphicsPath RoundedRectangle(Rectangle bounds, int radius)
        {
            int diameter = radius * 2;
            var path = new GraphicsPath();
            path.AddArc(bounds.Left, bounds.Top, diameter, diameter, 180, 90);
            path.AddArc(bounds.Right - diameter, bounds.Top, diameter, diameter, 270, 90);
            path.AddArc(bounds.Right - diameter, bounds.Bottom - diameter, diameter, diameter, 0, 90);
            path.AddArc(bounds.Left, bounds.Bottom - diameter, diameter, diameter, 90, 90);
            path.CloseFigure();
            return path;
        }

        [DllImport("user32.dll")]
        private static extern bool DestroyIcon(IntPtr handle);
    }
}
