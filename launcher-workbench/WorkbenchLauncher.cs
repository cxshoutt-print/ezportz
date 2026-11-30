// Foxhound / PortWatch Workbench. C# 5, .NET Framework 4.x.
// Controller receipts are authoritative. Closing this UI never stops a managed session.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Security.Cryptography;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace PortWatchWorkbench
{
    internal static class WorkbenchProgram
    {
        [STAThread]
        private static int Main(string[] args)
        {
            for (int i = 0; i + 1 < args.Length; i++)
                if (String.Equals(args[i], "--self-test-output", StringComparison.OrdinalIgnoreCase))
                    return WorkbenchContractChecks.Run(Path.GetFullPath(args[i + 1]));
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            string configPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "workbench.config.json");
            for (int i = 0; i < args.Length; i++)
            {
                if (String.Equals(args[i], "--config", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                    configPath = Path.GetFullPath(args[++i]);
            }
            Application.Run(new WorkbenchForm(configPath));
            return 0;
        }
    }

    internal static class WorkbenchTheme
    {
        internal static readonly Color Background = Color.FromArgb(12, 13, 29);
        internal static readonly Color Card = Color.FromArgb(22, 24, 46);
        internal static readonly Color CardTop = Color.FromArgb(29, 31, 58);
        internal static readonly Color Border = Color.FromArgb(49, 51, 78);
        internal static readonly Color Text = Color.FromArgb(243, 243, 251);
        internal static readonly Color Muted = Color.FromArgb(153, 160, 185);
        internal static readonly Color Cyan = Color.FromArgb(63, 226, 226);
        internal static readonly Color Pink = Color.FromArgb(255, 79, 157);
        internal static readonly Color Orange = Color.FromArgb(255, 174, 107);
        internal static readonly Color Green = Color.FromArgb(110, 221, 169);
        internal static readonly Color Red = Color.FromArgb(255, 117, 139);
        internal static readonly Font Body = new Font("Segoe UI", 9.5f);
        internal static readonly Font Small = new Font("Segoe UI", 8.25f);
        internal static readonly Font Tiny = new Font("Segoe UI", 7.5f);
        internal static readonly Font Bold = new Font("Segoe UI Semibold", 10f, FontStyle.Bold);
        internal static readonly Font Title = new Font("Segoe UI Semibold", 17f, FontStyle.Bold);
        internal static readonly Font Hero = new Font("Segoe UI Semibold", 43f, FontStyle.Bold);
        internal static readonly Font Number = new Font("Segoe UI Semibold", 25f, FontStyle.Bold);
        internal static readonly Font Mono = new Font("Consolas", 8.5f);

        internal static Label Label(string text, Font font, Color color)
        {
            return new Label { Text = text, Font = font, ForeColor = color, BackColor = Color.Transparent,
                AutoSize = false, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft };
        }
        internal static void DrawText(Graphics g, string text, Font font, Color color, RectangleF bounds, StringAlignment align)
        {
            using (SolidBrush brush = new SolidBrush(color))
            using (StringFormat format = new StringFormat(StringFormatFlags.NoWrap))
            {
                format.Trimming = StringTrimming.EllipsisCharacter;
                format.Alignment = align;
                format.LineAlignment = StringAlignment.Center;
                g.DrawString(text ?? "", font, brush, bounds, format);
            }
        }
        internal static void DrawText(Graphics g, string text, Font font, Color color, float x, float y, float width, float height)
        {
            DrawText(g, text, font, color, new RectangleF(x, y, Math.Max(0, width), height), StringAlignment.Near);
        }
        internal static GraphicsPath Rounded(RectangleF r, float radius)
        {
            float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
            GraphicsPath p = new GraphicsPath();
            if (d <= 0) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }
        internal static string NumberText(double? value, string format)
        {
            return value.HasValue && !Double.IsNaN(value.Value) && !Double.IsInfinity(value.Value)
                ? value.Value.ToString(format, CultureInfo.InvariantCulture) : "N/A";
        }
        internal static string Metric(double? value, string suffix, string format)
        {
            return value.HasValue ? NumberText(value, format) + suffix : "N/A";
        }
        internal static string ShortCommit(string value)
        {
            if (String.IsNullOrWhiteSpace(value)) return "not reported";
            return value.Length > 10 ? value.Substring(0, 10) : value;
        }
        internal static string Clean(string text, int length)
        {
            if (text == null) return "";
            StringBuilder result = new StringBuilder();
            foreach (char c in text)
            {
                if (!Char.IsControl(c) || c == '\t') result.Append(c);
                else if (c == '\n' || c == '\r') result.Append(' ');
                if (result.Length >= length) break;
            }
            return result.ToString();
        }
    }

    internal sealed class AccentButton : Button
    {
        internal Color Accent = WorkbenchTheme.Cyan;
        internal bool Filled;
        internal bool Selected;
        private bool hovered;
        internal AccentButton(string text)
        {
            Text = text;
            Font = WorkbenchTheme.Bold;
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            ForeColor = WorkbenchTheme.Text;
            BackColor = WorkbenchTheme.Card;
            Cursor = Cursors.Hand;
            Height = 35;
            TabStop = true;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        }
        protected override void OnMouseEnter(EventArgs e) { hovered = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hovered = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            RectangleF r = new RectangleF(1, 1, Width - 2, Height - 2);
            Color fill = Filled && Enabled ? Accent : (hovered || Selected ? WorkbenchTheme.CardTop : WorkbenchTheme.Card);
            using (GraphicsPath p = WorkbenchTheme.Rounded(r, 7))
            using (SolidBrush b = new SolidBrush(fill))
            using (Pen pen = new Pen(Enabled && (Selected || hovered) ? Accent : WorkbenchTheme.Border))
            {
                e.Graphics.FillPath(b, p);
                e.Graphics.DrawPath(pen, p);
            }
            Color fg = !Enabled ? Color.FromArgb(92, 98, 120) : (Filled ? WorkbenchTheme.Background : WorkbenchTheme.Text);
            WorkbenchTheme.DrawText(e.Graphics, Text, Font, fg, new RectangleF(8, 0, Width - 16, Height), StringAlignment.Center);
            if (Focused && ShowFocusCues)
                ControlPaint.DrawFocusRectangle(e.Graphics, new Rectangle(5, 5, Width - 10, Height - 10), fg, fill);
        }
    }

    internal sealed class CardPanel : Panel
    {
        internal Color Accent = WorkbenchTheme.Border;
        internal CardPanel()
        {
            BackColor = WorkbenchTheme.Card;
            Padding = new Padding(14);
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using (Pen p = new Pen(WorkbenchTheme.Border))
                e.Graphics.DrawRectangle(p, 0, 0, Math.Max(0, Width - 1), Math.Max(0, Height - 1));
            using (SolidBrush b = new SolidBrush(Accent))
                e.Graphics.FillRectangle(b, 0, 0, 3, Height);
        }
    }

    internal sealed class SunsetHeader : Control
    {
        internal string BuildText = "Candidate / waiting for controller";
        internal string StateText = "CONNECTING";
        internal Color StateColor = WorkbenchTheme.Muted;
        internal SunsetHeader()
        {
            DoubleBuffered = true;
            Height = 96;
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (LinearGradientBrush b = new LinearGradientBrush(ClientRectangle,
                Color.FromArgb(30, 23, 59), Color.FromArgb(69, 29, 66), 0f))
                g.FillRectangle(b, ClientRectangle);
            float sunX = Math.Max(590, Width - 300);
            using (LinearGradientBrush b = new LinearGradientBrush(new RectangleF(sunX, -58, 150, 150),
                WorkbenchTheme.Orange, WorkbenchTheme.Pink, 90f))
                g.FillEllipse(b, sunX, -58, 150, 150);
            using (Pen p = new Pen(Color.FromArgb(80, 16, 18, 36), 2))
            {
                for (int y = 37; y < 94; y += 9) g.DrawLine(p, sunX - 8, y, sunX + 158, y);
            }
            DrawPalm(g, Width - 63, 95, 77, false);
            DrawPalm(g, Width - 170, 95, 58, true);
            using (Pen p = new Pen(WorkbenchTheme.Pink, 3)) g.DrawLine(p, 24, 24, 24, 70);
            WorkbenchTheme.DrawText(g, "FOXHOUND", WorkbenchTheme.Title, WorkbenchTheme.Text, 40, 18, 300, 31);
            WorkbenchTheme.DrawText(g, "PORTWATCH WORKBENCH  /  ROAD TO 120", WorkbenchTheme.Small, WorkbenchTheme.Cyan, 42, 49, 500, 22);
            WorkbenchTheme.DrawText(g, BuildText, WorkbenchTheme.Small, Color.FromArgb(207, 192, 216), 420, 20, Math.Max(100, Width - 755), 25);
            WorkbenchTheme.DrawText(g, StateText, WorkbenchTheme.Bold, StateColor, 420, 46, Math.Max(100, Width - 755), 28);
        }
        private static void DrawPalm(Graphics g, float x, float ground, float height, bool leanLeft)
        {
            float tipX = x + (leanLeft ? -13 : 12);
            float top = ground - height;
            using (Pen trunk = new Pen(Color.FromArgb(230, 13, 16, 34), 4))
            {
                g.DrawBezier(trunk, x, ground, x + 6, ground - height / 3, tipX - 5, top + 20, tipX, top);
                for (int i = 0; i < 7; i++)
                {
                    double a = (i - 3) * .40 - Math.PI / 2;
                    float endX = tipX + (float)Math.Cos(a) * 39;
                    float endY = top + (float)Math.Sin(a) * 22 + 15;
                    g.DrawBezier(trunk, tipX, top, tipX + (endX - tipX) * .5f, top - 13, endX, endY - 5, endX, endY + 8);
                }
            }
        }
    }

    internal static class JsonValue
    {
        internal static Dictionary<string, object> Bag(object value)
        {
            IDictionary<string, object> source = value as IDictionary<string, object>;
            Dictionary<string, object> result = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            if (source != null) foreach (KeyValuePair<string, object> item in source) result[item.Key] = item.Value;
            return result;
        }
        internal static object Get(Dictionary<string, object> bag, string key)
        {
            object value;
            return bag != null && bag.TryGetValue(key, out value) ? value : null;
        }
        internal static string String(Dictionary<string, object> bag, string key, string fallback)
        {
            object value = Get(bag, key);
            return value == null ? fallback : Convert.ToString(value, CultureInfo.InvariantCulture);
        }
        internal static bool Bool(Dictionary<string, object> bag, string key)
        {
            object value = Get(bag, key);
            bool parsed;
            return value is bool ? (bool)value : Boolean.TryParse(Convert.ToString(value), out parsed) && parsed;
        }
        internal static double? Number(Dictionary<string, object> bag, string key)
        {
            object value = Get(bag, key);
            if (value == null || value is bool) return null;
            double parsed;
            return Double.TryParse(Convert.ToString(value, CultureInfo.InvariantCulture), NumberStyles.Float,
                CultureInfo.InvariantCulture, out parsed) && !Double.IsNaN(parsed) && !Double.IsInfinity(parsed) ? (double?)parsed : null;
        }
        internal static double? NonNegative(Dictionary<string, object> bag, string key)
        {
            double? value = Number(bag, key);
            return value.HasValue && value.Value >= 0 ? value : null;
        }
        internal static DateTime? Date(Dictionary<string, object> bag, string key)
        {
            DateTimeOffset parsed;
            string text = String(bag, key, "");
            return DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out parsed)
                ? (DateTime?)parsed.UtcDateTime : null;
        }
        internal static object[] Array(Dictionary<string, object> bag, string key)
        {
            object value = Get(bag, key);
            object[] array = value as object[];
            if (array != null) return array;
            ArrayList list = value as ArrayList;
            return list == null ? new object[0] : list.ToArray();
        }
        internal static double[] Numbers(Dictionary<string, object> bag, string key)
        {
            List<double> result = new List<double>();
            foreach (object item in Array(bag, key))
            {
                double parsed;
                if (Double.TryParse(Convert.ToString(item, CultureInfo.InvariantCulture), NumberStyles.Float,
                    CultureInfo.InvariantCulture, out parsed) && !Double.IsNaN(parsed) && !Double.IsInfinity(parsed) && parsed >= 0)
                    result.Add(parsed);
            }
            return result.ToArray();
        }
        internal static double[] PercentSlots(Dictionary<string, object> bag, string key)
        {
            List<double> result = new List<double>();
            foreach (object item in Array(bag, key))
            {
                double parsed;
                bool known = Double.TryParse(Convert.ToString(item, CultureInfo.InvariantCulture),
                    NumberStyles.Float, CultureInfo.InvariantCulture, out parsed);
                if (!known || item == null || Double.IsNaN(parsed) || Double.IsInfinity(parsed) || parsed < 0 || parsed > 100) parsed = Double.NaN;
                result.Add(parsed);
            }
            return result.ToArray();
        }
        internal static Dictionary<string, object> ReadFile(string path, int maxBytes)
        {
            FileInfo info = new FileInfo(path);
            if (!info.Exists) throw new IOException("Waiting for the controller status file.");
            if (info.Length > maxBytes) throw new IOException("Status file is larger than the supported limit.");
            using (FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (StreamReader reader = new StreamReader(stream, Encoding.UTF8, true))
            {
                JavaScriptSerializer serializer = new JavaScriptSerializer { MaxJsonLength = maxBytes, RecursionLimit = 32 };
                return Bag(serializer.DeserializeObject(reader.ReadToEnd()));
            }
        }
    }

    internal sealed class WorkbenchConfig
    {
        internal string ConfigPath, ControllerPath, StatusPath, StateRoot, RepositoryRoot, CandidatePath, CandidateSha256, UpstreamCommit;
        internal string LocalRepository, UpstreamRepository, LocalProgressPath, LocalProgressSubjectPath, LocalProgressInputPath, ProfileProofRoot;
        internal string[] LocalProgressEvidenceRoots = new string[0];
        internal string WebViewSdkDirectory, WebViewUserDataDirectory, WebViewCoreSha256, WebViewWinFormsSha256, WebViewLoaderSha256;
        internal string Error;
        internal bool IsValid { get { return String.IsNullOrEmpty(Error); } }
        internal static WorkbenchConfig Load(string path)
        {
            WorkbenchConfig c = new WorkbenchConfig();
            c.ConfigPath = Path.GetFullPath(path);
            c.UpstreamRepository = "readmet3xt-lab/foxhound";
            c.LocalRepository = "";
            try
            {
                Dictionary<string, object> d = JsonValue.ReadFile(c.ConfigPath, 262144);
                double? version = JsonValue.Number(d, "schema");
                if (!version.HasValue) version = JsonValue.Number(d, "schemaVersion");
                if (!version.HasValue || version.Value != 1) throw new InvalidDataException("Configuration must use schema 1.");
                c.ControllerPath = RequiredPath(d, "controllerPath");
                c.StatusPath = RequiredPath(d, "statusPath");
                c.StateRoot = RequiredPath(d, "stateRoot");
                c.RepositoryRoot = RequiredPath(d, "repositoryRoot");
                if (!File.Exists(c.ControllerPath) || !String.Equals(Path.GetExtension(c.ControllerPath), ".ps1", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("The configured controller script is unavailable.");
                if (!Directory.Exists(c.RepositoryRoot)) throw new InvalidDataException("The configured repository folder is unavailable.");
                c.CandidatePath = JsonValue.String(d, "candidatePath", "");
                c.CandidateSha256 = JsonValue.String(d, "candidateSha256", "");
                c.UpstreamCommit = JsonValue.String(d, "upstreamCommit", "");
                c.LocalRepository = JsonValue.String(d, "localRepository", JsonValue.String(d, "portWatchLocalRepository", ""));
                c.LocalProgressPath = JsonValue.String(d, "localProgressPath", "");
                c.LocalProgressSubjectPath = JsonValue.String(d, "localProgressSubjectPath", "");
                c.LocalProgressInputPath = JsonValue.String(d, "localProgressInputPath", "");
                c.ProfileProofRoot = JsonValue.String(d, "profileProofRoot", "");
                c.LocalProgressEvidenceRoots = JsonValue.Array(d, "localProgressEvidenceRoots").Select(v => Convert.ToString(v)).Where(v => !String.IsNullOrWhiteSpace(v)).ToArray();
                foreach (string optional in new[] { c.LocalProgressSubjectPath, c.LocalProgressInputPath }.Concat(c.LocalProgressEvidenceRoots))
                    if (!String.IsNullOrEmpty(optional) && !Path.IsPathRooted(optional))
                        throw new InvalidDataException("Local progress paths and evidence roots must be absolute.");
                if (!String.IsNullOrEmpty(c.LocalProgressPath) && !Path.IsPathRooted(c.LocalProgressPath))
                    throw new InvalidDataException("localProgressPath must be an absolute path when configured.");
                c.UpstreamRepository = JsonValue.String(d, "upstreamRepository", JsonValue.String(d, "portWatchUpstreamRepository", "readmet3xt-lab/foxhound"));
                c.WebViewSdkDirectory = JsonValue.String(d, "webView2SdkDirectory", "");
                c.WebViewUserDataDirectory = JsonValue.String(d, "webView2UserDataDirectory", "");
                c.WebViewCoreSha256 = JsonValue.String(d, "webView2CoreSha256", "");
                c.WebViewWinFormsSha256 = JsonValue.String(d, "webView2WinFormsSha256", "");
                c.WebViewLoaderSha256 = JsonValue.String(d, "webView2LoaderSha256", "");
            }
            catch (Exception e) { c.Error = WorkbenchTheme.Clean(e.Message, 300); }
            return c;
        }
        private static string RequiredPath(Dictionary<string, object> d, string name)
        {
            string value = JsonValue.String(d, name, "");
            if (String.IsNullOrWhiteSpace(value) || !Path.IsPathRooted(value))
                throw new InvalidDataException("Configuration needs an absolute " + name + ".");
            return Path.GetFullPath(value);
        }
    }

    internal sealed class TelemetryStatus
    {
        internal DateTime? UpdatedUtc;
        internal string RequestId, Action, State, Message, Error, CandidateLabel, CandidateCommit, UpstreamCommit, FgStatus;
        internal double? ProgressPercent, NativeFps, VendorShownFps, OnePercentLowFps, P99FrameMs;
        internal string RuntimeSha256, ProfileSha256, HardwareId, RunId, ControllerPid, ControllerCreationFileTime, LocalSubjectError;
        internal bool? ProfileVerifiedForWindow;
        internal bool GameOwned, CanStop, CanCancel;
        internal HashSet<string> AllowedActions = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        internal Dictionary<string, object> Metrics = new Dictionary<string, object>();
        internal Dictionary<string, object> EffectiveProfile = new Dictionary<string, object>();
        internal Dictionary<string, object> LocalProgress = new Dictionary<string, object>();
        internal double[] FrameTimesMs = new double[0], LogicalCpuPercent = new double[0];
        internal List<Dictionary<string, object>> Logs = new List<Dictionary<string, object>>();
        internal List<Dictionary<string, object>> History = new List<Dictionary<string, object>>();
        internal List<Dictionary<string, object>> Outbox = new List<Dictionary<string, object>>();
        internal bool IsFresh(DateTime now)
        {
            if (!UpdatedUtc.HasValue) return false;
            double age = (now - UpdatedUtc.Value).TotalSeconds;
            return age >= -2 && age <= 5;
        }
        internal static TelemetryStatus Parse(Dictionary<string, object> d)
        {
            if (JsonValue.Number(d, "schemaVersion") != 1) throw new InvalidDataException("Controller status schema is not supported.");
            TelemetryStatus s = new TelemetryStatus();
            s.UpdatedUtc = JsonValue.Date(d, "updatedUtc");
            s.RequestId = JsonValue.String(d, "requestId", "");
            s.Action = JsonValue.String(d, "action", "");
            s.State = WorkbenchTheme.Clean(JsonValue.String(d, "state", "unknown"), 40);
            s.Message = WorkbenchTheme.Clean(JsonValue.String(d, "message", ""), 900);
            s.Error = WorkbenchTheme.Clean(JsonValue.String(d, "error", ""), 900);
            s.CandidateLabel = WorkbenchTheme.Clean(JsonValue.String(d, "candidateLabel", "Candidate"), 100);
            s.CandidateCommit = WorkbenchTheme.Clean(JsonValue.String(d, "candidateCommit", ""), 80);
            s.UpstreamCommit = WorkbenchTheme.Clean(JsonValue.String(d, "upstreamCommit", ""), 80);
            s.FgStatus = WorkbenchTheme.Clean(JsonValue.String(d, "fgStatus", "not reported"), 100);
            s.RuntimeSha256 = JsonValue.String(d, "runtimeSha256", JsonValue.String(d, "candidateSha256", ""));
            s.ProfileSha256 = JsonValue.String(d, "profileSha256", "");
            s.HardwareId = JsonValue.String(d, "hardwareId", "");
            s.RunId = JsonValue.String(d, "runId", "");
            s.ControllerPid = JsonValue.String(d, "controllerPid", "");
            s.ControllerCreationFileTime = JsonValue.String(d, "controllerCreationFileTime", "");
            object verifiedProfile = JsonValue.Get(d, "profileVerifiedForWindow");
            s.ProfileVerifiedForWindow = verifiedProfile is bool ? (bool?)verifiedProfile : null;
            s.ProgressPercent = JsonValue.NonNegative(d, "progressPercent");
            s.NativeFps = JsonValue.NonNegative(d, "nativeFps");
            s.VendorShownFps = JsonValue.NonNegative(d, "vendorShownFps");
            s.OnePercentLowFps = JsonValue.NonNegative(d, "onePercentLowFps");
            s.P99FrameMs = JsonValue.NonNegative(d, "p99FrameMs");
            s.GameOwned = JsonValue.Bool(d, "gameOwned");
            s.CanStop = JsonValue.Bool(d, "canStop");
            s.CanCancel = JsonValue.Bool(d, "canCancel");
            foreach (object a in JsonValue.Array(d, "allowedActions")) s.AllowedActions.Add(Convert.ToString(a));
            s.Metrics = JsonValue.Bag(JsonValue.Get(d, "gfxMetrics"));
            s.EffectiveProfile = JsonValue.Bag(JsonValue.Get(d, "effectiveProfile"));
            s.LocalProgress = JsonValue.Bag(JsonValue.Get(d, "localProgress"));
            s.FrameTimesMs = JsonValue.Numbers(d, "frameTimesMs").Reverse().Take(180).Reverse().ToArray();
            s.LogicalCpuPercent = JsonValue.PercentSlots(s.Metrics, "logicalCpuPercent").Take(64).ToArray();
            foreach (object row in JsonValue.Array(d, "logEntries").Reverse().Take(200).Reverse()) s.Logs.Add(JsonValue.Bag(row));
            foreach (object row in JsonValue.Array(d, "history").Take(200)) s.History.Add(JsonValue.Bag(row));
            foreach (object row in JsonValue.Array(d, "outbox").Take(200)) s.Outbox.Add(JsonValue.Bag(row));
            return s;
        }
    }

    internal sealed class TelemetryCanvas : Control
    {
        internal TelemetryStatus Status;
        internal bool Fresh;
        internal string WaitingMessage = "Waiting for live telemetry";
        internal TelemetryCanvas()
        {
            DoubleBuffered = true;
            BackColor = WorkbenchTheme.Card;
            AccessibleName = "Live native telemetry";
            ResizeRedraw = true;
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (LinearGradientBrush b = new LinearGradientBrush(ClientRectangle, WorkbenchTheme.CardTop, WorkbenchTheme.Card, 90f))
                g.FillRectangle(b, ClientRectangle);
            using (SolidBrush b = new SolidBrush(WorkbenchTheme.Pink)) g.FillRectangle(b, 0, 0, 4, Height);
            using (Pen p = new Pen(WorkbenchTheme.Border)) g.DrawRectangle(p, 0, 0, Width - 1, Height - 1);
            float x = 20, w = Width - 40;
            TelemetryStatus s = Status;
            bool live = s != null && Fresh;
            string title = s == null ? "NATIVE TELEMETRY" : s.CandidateLabel.ToUpperInvariant();
            WorkbenchTheme.DrawText(g, title, WorkbenchTheme.Bold, WorkbenchTheme.Text, x, 11, w - 92, 22);
            WorkbenchTheme.DrawText(g, live ? "LIVE" : "NO LIVE DATA", WorkbenchTheme.Tiny, live ? WorkbenchTheme.Green : WorkbenchTheme.Orange,
                new RectangleF(Width - 122, 14, 101, 19), StringAlignment.Far);
            string effective = EffectiveSummary(s);
            WorkbenchTheme.DrawText(g, effective, WorkbenchTheme.Small, WorkbenchTheme.Muted, x, 34, w, 20);
            WorkbenchTheme.DrawText(g, live ? WorkbenchTheme.NumberText(s.NativeFps, "0.0") : "—", WorkbenchTheme.Hero,
                live ? WorkbenchTheme.Text : WorkbenchTheme.Muted, x - 3, 53, w * .53f, 72);
            WorkbenchTheme.DrawText(g, "NATIVE FPS", WorkbenchTheme.Tiny, WorkbenchTheme.Cyan, x + 2, 120, w * .5f, 18);
            WorkbenchTheme.DrawText(g, live ? WorkbenchTheme.NumberText(s.VendorShownFps, "0.0") : "—",
                WorkbenchTheme.Number, WorkbenchTheme.Pink, x + w * .57f, 65, w * .43f, 43);
            WorkbenchTheme.DrawText(g, "DISPLAYED FPS · VENDOR", WorkbenchTheme.Tiny, WorkbenchTheme.Muted, x + w * .57f, 106, w * .43f, 18);
            WorkbenchTheme.DrawText(g, live ? "FG  " + s.FgStatus : WaitingMessage, WorkbenchTheme.Tiny,
                live ? WorkbenchTheme.Muted : WorkbenchTheme.Orange, x + w * .57f, 125, w * .43f, 18);
            DrawBar(g, new RectangleF(x, 148, w, 5), live ? Ratio(s.NativeFps, 120) : null, WorkbenchTheme.Cyan);
            WorkbenchTheme.DrawText(g, "Live FPS / target; gameplay qualification separate", WorkbenchTheme.Tiny, WorkbenchTheme.Muted, x, 157, w * .84f, 19);
            WorkbenchTheme.DrawText(g, live && s.NativeFps.HasValue ? Math.Min(100, s.NativeFps.Value / 120 * 100).ToString("0.0", CultureInfo.InvariantCulture) + "%" : "N/A",
                WorkbenchTheme.Tiny, WorkbenchTheme.Cyan, new RectangleF(x + w * .85f, 157, w * .15f, 19), StringAlignment.Far);
            WorkbenchTheme.DrawText(g, "Frame time · 1s medians", WorkbenchTheme.Small, WorkbenchTheme.Text, x, 183, w * .64f, 21);
            WorkbenchTheme.DrawText(g, "P99  " + (live ? WorkbenchTheme.Metric(s.P99FrameMs, " ms", "0.0") : "N/A"),
                WorkbenchTheme.Small, WorkbenchTheme.Muted, new RectangleF(x + w * .60f, 183, w * .40f, 21), StringAlignment.Far);
            DrawGraph(g, new RectangleF(x, 210, w, 70), live ? s.FrameTimesMs : new double[0]);
            WorkbenchTheme.DrawText(g, "1% low  " + (live ? WorkbenchTheme.Metric(s.OnePercentLowFps, " FPS", "0.0") : "N/A"),
                WorkbenchTheme.Tiny, WorkbenchTheme.Muted, x, 285, w, 18);

            Dictionary<string, object> m = s == null ? new Dictionary<string, object>() : s.Metrics;
            string gpu = live ? JsonValue.String(m, "gpuName", "GPU · not reported") : "GPU · waiting for sensors";
            WorkbenchTheme.DrawText(g, gpu, WorkbenchTheme.Bold, WorkbenchTheme.Text, x, 315, w, 24);
            float half = w * .5f;
            DrawMetric(g, x, 343, half, "LOAD", live ? Metric(m, "gpuLoadPercent", "%", "0") : "N/A", WorkbenchTheme.Cyan);
            DrawMetric(g, x + half, 343, half, "TEMP / HOTSPOT",
                live ? Metric(m, "gpuTemperatureC", "°", "0") + " / " + Metric(m, "gpuHotspotC", "°", "0") : "N/A", WorkbenchTheme.Orange);
            DrawMetric(g, x, 367, half, "POWER", live ? Metric(m, "powerW", " W", "0") : "N/A", WorkbenchTheme.Text);
            DrawMetric(g, x + half, 367, half, "CLOCK", live ? Metric(m, "gpuClockMhz", " MHz", "0") : "N/A", WorkbenchTheme.Text);
            WorkbenchTheme.DrawText(g, "VRAM", WorkbenchTheme.Tiny, WorkbenchTheme.Muted, x, 396, 55, 18);
            WorkbenchTheme.DrawText(g, live ? Memory(m, "vramUsedMiB", "vramTotalMiB") : "N/A", WorkbenchTheme.Tiny, WorkbenchTheme.Text,
                new RectangleF(x + 55, 396, w - 55, 18), StringAlignment.Far);
            DrawBar(g, new RectangleF(x, 419, w, 5), live ? Ratio(JsonValue.NonNegative(m, "vramUsedMiB"), JsonValue.NonNegative(m, "vramTotalMiB")) : null, WorkbenchTheme.Pink);

            string cpu = live ? JsonValue.String(m, "cpuName", "CPU · not reported") : "CPU · waiting for sensors";
            WorkbenchTheme.DrawText(g, cpu, WorkbenchTheme.Bold, WorkbenchTheme.Text, x, 440, w, 24);
            DrawMetric(g, x, 468, half, "LOAD / TEMP", live ? Metric(m, "cpuLoadPercent", "%", "0") + " / " + Metric(m, "cpuTemperatureC", "°", "0") : "N/A", WorkbenchTheme.Cyan);
            DrawMetric(g, x + half, 468, half, "CLOCK", live ? Metric(m, "cpuClockMhz", " MHz", "0") : "N/A", WorkbenchTheme.Text);
            DrawMetric(g, x, 493, half, "RAM", live ? Memory(m, "ramUsedMiB", "ramTotalMiB") : "N/A", WorkbenchTheme.Text);
            DrawMetric(g, x + half, 493, half, "DRAWS", live ? Metric(m, "drawsPerFrame", " / frame", "N0") : "N/A", WorkbenchTheme.Text);
            DrawCpu(g, new RectangleF(x, 524, w, 31), live ? s.LogicalCpuPercent : new double[0]);
            if (Height > 590)
            {
                WorkbenchTheme.DrawText(g, "PORT LOG", WorkbenchTheme.Tiny, WorkbenchTheme.Muted, x, 572, w, 18);
                DrawLogs(g, new RectangleF(x, 596, w, Height - 608), s == null ? null : s.Logs);
            }
        }
        internal static string EffectiveSummary(TelemetryStatus s)
        {
            if (s == null) return "D3D12 · effective resolution N/A · DLSS N/A";
            Dictionary<string, object> p = s.EffectiveProfile;
            double? ow = JsonValue.Number(p, "outputWidth"), oh = JsonValue.Number(p, "outputHeight");
            string resolution = ow.HasValue && oh.HasValue ? ow.Value.ToString("0") + " × " + oh.Value.ToString("0") : "resolution N/A";
            return "D3D12 · " + resolution + " · DLSS " + JsonValue.String(p, "dlssMode", "N/A");
        }
        private static string Metric(Dictionary<string, object> m, string key, string suffix, string format)
        {
            return WorkbenchTheme.Metric(JsonValue.NonNegative(m, key), suffix, format);
        }
        private static string Memory(Dictionary<string, object> m, string used, string total)
        {
            double? u = JsonValue.NonNegative(m, used), t = JsonValue.NonNegative(m, total);
            if (!u.HasValue) return "N/A";
            return (u.Value / 1024).ToString("0.00", CultureInfo.InvariantCulture) + " / " +
                (t.HasValue ? (t.Value / 1024).ToString("0.0", CultureInfo.InvariantCulture) : "N/A") + " GiB";
        }
        private static double? Ratio(double? numerator, double? denominator)
        {
            return numerator.HasValue && denominator.HasValue && denominator.Value > 0
                ? (double?)Math.Max(0, Math.Min(1, numerator.Value / denominator.Value)) : null;
        }
        private static void DrawBar(Graphics g, RectangleF r, double? ratio, Color color)
        {
            using (SolidBrush b = new SolidBrush(Color.FromArgb(48, 50, 77))) g.FillRectangle(b, r);
            if (ratio.HasValue)
                using (SolidBrush b = new SolidBrush(color)) g.FillRectangle(b, r.X, r.Y, r.Width * (float)ratio.Value, r.Height);
        }
        private static void DrawMetric(Graphics g, float x, float y, float width, string label, string value, Color color)
        {
            WorkbenchTheme.DrawText(g, label, WorkbenchTheme.Tiny, WorkbenchTheme.Muted, x, y, width * .41f, 21);
            WorkbenchTheme.DrawText(g, value, WorkbenchTheme.Small, color, x + width * .41f, y, width * .57f, 21);
        }
        private static void DrawGraph(Graphics g, RectangleF r, double[] points)
        {
            using (SolidBrush b = new SolidBrush(Color.FromArgb(14, 19, 39))) g.FillRectangle(b, r);
            using (Pen p = new Pen(Color.FromArgb(40, 56, 77)))
            {
                for (int i = 1; i < 4; i++) g.DrawLine(p, r.X, r.Y + r.Height * i / 4, r.Right, r.Y + r.Height * i / 4);
            }
            if (points == null || points.Length < 2)
            {
                WorkbenchTheme.DrawText(g, "Waiting for report medians", WorkbenchTheme.Small, WorkbenchTheme.Muted, r, StringAlignment.Center);
                return;
            }
            double max = Math.Max(16.67, points.Max() * 1.12);
            PointF[] line = new PointF[points.Length];
            for (int i = 0; i < points.Length; i++)
                line[i] = new PointF(r.X + r.Width * i / (points.Length - 1), r.Bottom - (float)(points[i] / max) * r.Height);
            PointF[] fill = new PointF[line.Length + 2];
            Array.Copy(line, fill, line.Length);
            fill[line.Length] = new PointF(r.Right, r.Bottom);
            fill[line.Length + 1] = new PointF(r.X, r.Bottom);
            using (SolidBrush b = new SolidBrush(Color.FromArgb(30, WorkbenchTheme.Cyan))) g.FillPolygon(b, fill);
            using (Pen p = new Pen(WorkbenchTheme.Cyan, 1.7f)) g.DrawLines(p, line);
            WorkbenchTheme.DrawText(g, points[points.Length - 1].ToString("0.0", CultureInfo.InvariantCulture) + " ms",
                WorkbenchTheme.Tiny, WorkbenchTheme.Cyan, r.X + 7, r.Y + 2, 120, 18);
        }
        private static void DrawCpu(Graphics g, RectangleF r, double[] values)
        {
            int count = values == null || values.Length == 0 ? 12 : values.Length;
            float step = r.Width / count;
            for (int i = 0; i < count; i++)
            {
                float x = r.X + i * step;
                WorkbenchTheme.DrawText(g, (i + 1).ToString("00"), WorkbenchTheme.Tiny, WorkbenchTheme.Muted,
                    new RectangleF(x, r.Y, step - 3, 14), StringAlignment.Center);
                bool known = values != null && i < values.Length && values[i] <= 100;
                DrawBar(g, new RectangleF(x, r.Y + 19, Math.Max(2, step - 5), 5), known ? (double?)(values[i] / 100) : null, WorkbenchTheme.Cyan);
            }
            if (values == null || values.Length == 0)
                WorkbenchTheme.DrawText(g, "Logical CPU sensors N/A", WorkbenchTheme.Tiny, WorkbenchTheme.Muted, r.X, r.Bottom + 1, r.Width, 16);
        }
        private static void DrawLogs(Graphics g, RectangleF r, List<Dictionary<string, object>> logs)
        {
            int rows = Math.Max(0, (int)(r.Height / 19));
            if (rows == 0) return;
            if (logs == null || logs.Count == 0)
            {
                WorkbenchTheme.DrawText(g, "No controller log entries yet.", WorkbenchTheme.Mono, WorkbenchTheme.Muted, r.X, r.Y, r.Width, 19);
                return;
            }
            int start = Math.Max(0, logs.Count - rows);
            for (int i = start; i < logs.Count; i++)
            {
                Dictionary<string, object> row = logs[i];
                string level = JsonValue.String(row, "level", "info").ToLowerInvariant();
                Color c = level.Contains("error") ? WorkbenchTheme.Red : (level.Contains("warn") ? WorkbenchTheme.Orange :
                    (level.Contains("success") ? WorkbenchTheme.Green : WorkbenchTheme.Cyan));
                string stamp = JsonValue.String(row, "utc", "");
                DateTime? utc = JsonValue.Date(row, "utc");
                if (utc.HasValue) stamp = utc.Value.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
                WorkbenchTheme.DrawText(g, stamp + "  " + WorkbenchTheme.Clean(JsonValue.String(row, "message", ""), 500),
                    WorkbenchTheme.Mono, c, r.X, r.Y + (i - start) * 19, r.Width, 19);
            }
        }
    }

    internal sealed class ScoreCard : Control
    {
        internal string Category;
        internal PortWatchEntry Entry;
        internal Color Accent;
        internal ScoreCard(string category, Color accent)
        {
            Category = category; Accent = accent; Height = 108;
            DoubleBuffered = true; BackColor = WorkbenchTheme.Card; ResizeRedraw = true;
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            using (SolidBrush b = new SolidBrush(WorkbenchTheme.Card)) g.FillRectangle(b, ClientRectangle);
            using (Pen p = new Pen(WorkbenchTheme.Border)) g.DrawRectangle(p, 0, 0, Width - 1, Height - 1);
            using (SolidBrush b = new SolidBrush(Accent)) g.FillRectangle(b, 0, 0, 3, Height);
            WorkbenchTheme.DrawText(g, Category, WorkbenchTheme.Tiny, Accent, 15, 10, Width - 30, 18);
            string name = Entry == null ? "Waiting for published data" : Entry.Name;
            WorkbenchTheme.DrawText(g, name, WorkbenchTheme.Bold, WorkbenchTheme.Text, 15, 31, Width - 140, 25);
            string score = Entry != null && Entry.IsRated && Entry.ScorePercent.HasValue
                ? Entry.ScorePercent.Value.ToString("0.0", CultureInfo.InvariantCulture) + "%" : "UNRATED";
            WorkbenchTheme.DrawText(g, score, score == "UNRATED" ? WorkbenchTheme.Bold : WorkbenchTheme.Number,
                Entry != null && Entry.IsRated ? WorkbenchTheme.Text : WorkbenchTheme.Muted,
                new RectangleF(Math.Max(15, Width - 145), 31, 128, 39), StringAlignment.Far);
            string detail = Entry == null ? "Fetching official PortWatch sources" :
                (Entry.IsRated ? "RT " + Entry.RayTracingMode + " · " + Entry.Testers + " testers · " + Entry.Reports + " reports" : Entry.Status);
            if (Entry != null && !Entry.IsRated && Entry.PublishedScorePercent.HasValue)
                detail = Entry.PublishedScorePercent.Value.ToString("0.0", CultureInfo.InvariantCulture) + "% published · not rank eligible · " +
                    Entry.PublishedTesters + " testers";
            WorkbenchTheme.DrawText(g, detail, WorkbenchTheme.Small, WorkbenchTheme.Muted, 15, 76, Width - 30, 21);
        }
    }

    internal sealed class PinnedTelemetryForm : Form
    {
        internal readonly TelemetryCanvas Canvas;
        internal PinnedTelemetryForm()
        {
            Text = "Foxhound · live telemetry";
            BackColor = WorkbenchTheme.Background;
            ForeColor = WorkbenchTheme.Text;
            Size = new Size(505, 790);
            MinimumSize = new Size(450, 650);
            TopMost = true;
            ShowInTaskbar = true;
            Opacity = .97;
            StartPosition = FormStartPosition.Manual;
            Canvas = new TelemetryCanvas { Dock = DockStyle.Fill };
            Controls.Add(Canvas);
        }
    }
}

namespace PortWatchWorkbench
{
    internal sealed class WorkbenchForm : Form
    {
        private readonly string configPath;
        private WorkbenchConfig config;
        private TelemetryStatus status;
        private string statusReadError = "";
        private string lastActionMessage = "";
        private bool closing, settingProfile;
        private int statusReadBusy, fetchBusy, nominationBusy, progressEvalBusy, progressEvalSequence;
        private Dictionary<string, object> calculatedProgressCache;
        private DateTime nextLocalProgressUtc = DateTime.MinValue;
        private int uiGeneration;
        private DateTime nextPortWatchUtc = DateTime.MinValue;
        private DateTime nextIdleReconcileUtc = DateTime.MinValue;
        private readonly CancellationTokenSource networkCancellation = new CancellationTokenSource();
        private PortWatchClient portWatch;
        private PortWatchSnapshot portSnapshot;
        private PortWatchBrowserBridge bridge;
        private PinnedTelemetryForm pinned;
        private readonly Dictionary<string, AccentButton> actionButtons = new Dictionary<string, AccentButton>();
        private readonly Dictionary<string, AccentButton> navButtons = new Dictionary<string, AccentButton>();
        private readonly Dictionary<string, Control> pages = new Dictionary<string, Control>();
        private readonly Dictionary<string, PendingRequest> pending = new Dictionary<string, PendingRequest>();
        private readonly HashSet<string> queuedNominationPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
        private readonly ToolTip tips = new ToolTip();
        private SunsetHeader header;
        private Label candidateInfo, bottomStatus, sessionMessage, portInfo, toolkitInfo, bridgeInfo;
        private AccentButton benchmarkRunButton, labProfileButton;
        private ComboBox preset, consoleBox, outputBox, dlssBox, fgBox;
        private ComboBox capBox;
        private CheckBox labVerified, autoSubmit;
        private TelemetryCanvas dashboardTelemetry, fullTelemetry;
        private LocalGoalCard localScore;
        private ScoreCard upstreamScore, leaderScore;
        private Panel pageHost;
        private DataGridView historyGrid, outboxGrid;
        private FlowLayoutPanel toolkitCards;
        private RichTextBox fullLog;
        private AccentButton refreshPort, reconcile, pinButton, connectButton, submitButton;
        private string profileId = "performance";
        private string historySignature = "", outboxSignature = "", logSignature = "";
        private string queuedOutboxPath;
        private DateTime lastSuccessfulReconcileRequestedUtc = DateTime.MinValue;
        private readonly Dictionary<string, DateTime> nominationRetryUtc = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);

        private sealed class PendingRequest
        {
            internal string Id, Action, ReceiptPath;
            internal bool Accepted, Completed, Quiet;
            internal string State, Message, Error;
            internal DateTime CreatedUtc;
        }

        internal WorkbenchForm(string configFile)
        {
            configPath = configFile;
            config = WorkbenchConfig.Load(configFile);
            Text = "Foxhound · PortWatch Workbench";
            BackColor = WorkbenchTheme.Background;
            ForeColor = WorkbenchTheme.Text;
            Font = WorkbenchTheme.Body;
            Size = new Size(1380, 1000);
            MinimumSize = new Size(1180, 880);
            StartPosition = FormStartPosition.CenterScreen;
            AutoScaleMode = AutoScaleMode.Dpi;
            DoubleBuffered = true;
            BuildLayout();
            ApplyPreset(0);
            SetupPortWatch();
            timer.Interval = 1000;
            timer.Tick += delegate
            {
                PollStatus();
                UpdatePresentation();
                MaintainIdleStatus();
                EvaluateLocalProgressIfDue();
                if (DateTime.UtcNow >= nextPortWatchUtc) RefreshPortWatch();
            };
            Shown += delegate
            {
                Rectangle area = Screen.FromControl(this).WorkingArea;
                if (Height > area.Height - 35) Height = Math.Max(MinimumSize.Height, area.Height - 35);
                if (Width > area.Width - 35) Width = Math.Max(MinimumSize.Width, area.Width - 35);
                timer.Start();
                EvaluateLocalProgressIfDue();
                PollStatus();
                if (config.IsValid) StartAction("status", null);
                RefreshPortWatch();
            };
            FormClosing += OnClosing;
        }

        private void BuildLayout()
        {
            TableLayoutPanel root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3,
                BackColor = WorkbenchTheme.Background, Padding = new Padding(0), Margin = new Padding(0) };
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 96));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 31));
            Controls.Add(root);
            header = new SunsetHeader { Dock = DockStyle.Fill, Margin = new Padding(0) };
            root.Controls.Add(header, 0, 0);

            TableLayoutPanel body = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1,
                BackColor = WorkbenchTheme.Background, Margin = new Padding(0), Padding = new Padding(0) };
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 188));
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            root.Controls.Add(body, 0, 1);
            body.Controls.Add(BuildSidebar(), 0, 0);
            TableLayoutPanel workspace = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3,
                Padding = new Padding(0, 12, 14, 8), Margin = new Padding(0), BackColor = WorkbenchTheme.Background };
            workspace.RowStyles.Add(new RowStyle(SizeType.Absolute, 143));
            workspace.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
            workspace.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            body.Controls.Add(workspace, 1, 0);
            workspace.Controls.Add(BuildControls(), 0, 0);
            sessionMessage = WorkbenchTheme.Label("Reconciling the managed session…", WorkbenchTheme.Small, WorkbenchTheme.Muted);
            sessionMessage.Dock = DockStyle.Fill;
            workspace.Controls.Add(sessionMessage, 0, 1);
            pageHost = new Panel { Dock = DockStyle.Fill, BackColor = WorkbenchTheme.Background, Margin = new Padding(0) };
            workspace.Controls.Add(pageHost, 0, 2);
            AddPage("overview", BuildDashboard());
            AddPage("telemetry", BuildTelemetryPage());
            AddPage("benchmarks", BuildBenchmarksPage());
            AddPage("outbox", BuildOutboxPage());
            AddPage("toolkit", BuildToolkitPage());
            ShowPage("overview");

            bottomStatus = WorkbenchTheme.Label("Closing this window leaves the managed session running.", WorkbenchTheme.Small, WorkbenchTheme.Muted);
            bottomStatus.Dock = DockStyle.Fill;
            bottomStatus.Padding = new Padding(19, 0, 15, 0);
            root.Controls.Add(bottomStatus, 0, 2);
        }

        private Control BuildSidebar()
        {
            Panel sidebar = new Panel { Dock = DockStyle.Fill, BackColor = WorkbenchTheme.Background,
                Margin = new Padding(0), Padding = new Padding(14, 15, 14, 10) };
            TableLayoutPanel table = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 10,
                BackColor = WorkbenchTheme.Background, Margin = new Padding(0) };
            table.RowStyles.Add(new RowStyle(SizeType.Absolute, 112));
            for (int i = 0; i < 5; i++) table.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
            table.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            table.RowStyles.Add(new RowStyle(SizeType.Absolute, 41));
            table.RowStyles.Add(new RowStyle(SizeType.Absolute, 41));
            table.RowStyles.Add(new RowStyle(SizeType.Absolute, 87));
            sidebar.Controls.Add(table);
            candidateInfo = WorkbenchTheme.Label("CANDIDATE\nWaiting for controller\n\nUPSTREAM\n" + WorkbenchTheme.ShortCommit(config.UpstreamCommit),
                WorkbenchTheme.Small, WorkbenchTheme.Muted);
            candidateInfo.Dock = DockStyle.Fill;
            table.Controls.Add(candidateInfo, 0, 0);
            string[] ids = { "overview", "telemetry", "benchmarks", "outbox", "toolkit" };
            string[] labels = { "Overview", "Live telemetry", "Benchmarks", "Submission outbox", "PortWatch toolkit" };
            for (int i = 0; i < ids.Length; i++)
            {
                string id = ids[i];
                AccentButton button = new AccentButton(labels[i]) { Dock = DockStyle.Fill, Margin = new Padding(0, 3, 0, 4), Accent = WorkbenchTheme.Pink };
                button.Click += delegate { ShowPage(id); };
                table.Controls.Add(button, 0, i + 1);
                navButtons.Add(id, button);
            }
            reconcile = new AccentButton("Reconcile status") { Dock = DockStyle.Fill, Margin = new Padding(0, 3, 0, 3) };
            reconcile.Click += delegate
            {
                if (!config.IsValid)
                {
                    config = WorkbenchConfig.Load(configPath);
                    SetupPortWatch();
                }
                StartAction("status", null);
            };
            tips.SetToolTip(reconcile, "Read-only: verify controller ownership and refresh status. This never starts or stops the game.");
            table.Controls.Add(reconcile, 0, 7);
            pinButton = new AccentButton("Pin telemetry") { Dock = DockStyle.Fill, Margin = new Padding(0, 3, 0, 3) };
            pinButton.Click += delegate { TogglePinnedTelemetry(); };
            table.Controls.Add(pinButton, 0, 8);
            Label note = WorkbenchTheme.Label("120 FPS TARGET\nNative + generated tracked separately.\n\nClosing the launcher keeps your managed session alive.",
                WorkbenchTheme.Small, WorkbenchTheme.Muted);
            note.Dock = DockStyle.Fill;
            table.Controls.Add(note, 0, 9);
            return sidebar;
        }

        private Control BuildControls()
        {
            CardPanel card = new CardPanel { Dock = DockStyle.Fill, Margin = new Padding(0), Accent = WorkbenchTheme.Cyan, Padding = new Padding(14, 9, 12, 9) };
            TableLayoutPanel table = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 6, RowCount = 3,
                BackColor = Color.Transparent, Margin = new Padding(0) };
            float[] widths = { 28, 14, 17, 17, 13, 11 };
            foreach (float width in widths) table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, width));
            table.RowStyles.Add(new RowStyle(SizeType.Absolute, 21));
            table.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
            table.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            card.Controls.Add(table);
            string[] labels = { "PROFILE", "TITLE PRESET", "OUTPUT REQUEST", "UPSCALING", "FRAME GEN", "CAP" };
            for (int i = 0; i < labels.Length; i++)
            {
                Label l = WorkbenchTheme.Label(labels[i], WorkbenchTheme.Tiny, WorkbenchTheme.Muted);
                l.Dock = DockStyle.Fill;
                table.Controls.Add(l, i, 0);
            }
            preset = Combo(new[] { "Performance / FG 2×", "Balanced / FG 2×", "FG off / title upscaling", "PortWatch Lab / FG off", "Custom" });
            consoleBox = Combo(new[] { "Series S", "Series X" });
            outputBox = Combo(new[] { "1920 × 1080", "2560 × 1440", "3840 × 2160" });
            dlssBox = Combo(new[] { "Performance", "Balanced", "Quality", "Off / title" });
            fgBox = Combo(new[] { "2× / on", "Off" });
            capBox = Combo(new[] { "0 / title", "30", "40", "60", "90", "120" });
            capBox.Margin = new Padding(0);
            capBox.SelectedIndex = 5;
            table.Controls.Add(preset, 0, 1);
            table.Controls.Add(consoleBox, 1, 1);
            table.Controls.Add(outputBox, 2, 1);
            table.Controls.Add(dlssBox, 3, 1);
            table.Controls.Add(fgBox, 4, 1);
            table.Controls.Add(capBox, 5, 1);
            preset.SelectedIndexChanged += delegate
            {
                if (settingProfile) return;
                if (preset.SelectedIndex < 4) ApplyPreset(preset.SelectedIndex);
                else OnProfileEdited(preset, EventArgs.Empty);
            };
            consoleBox.SelectedIndexChanged += OnProfileEdited;
            outputBox.SelectedIndexChanged += OnProfileEdited;
            dlssBox.SelectedIndexChanged += OnProfileEdited;
            fgBox.SelectedIndexChanged += OnProfileEdited;
            capBox.SelectedIndexChanged += OnProfileEdited;
            tips.SetToolTip(capBox, "Requested native frame cap. 0 clears the runtime cap override; the title may still impose its own cap.");
            tips.SetToolTip(preset, "These are requested settings. Live telemetry only labels effective dimensions confirmed by the controller.");

            FlowLayoutPanel buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false, Margin = new Padding(0, 9, 0, 0), BackColor = Color.Transparent };
            table.Controls.Add(buttons, 0, 2);
            table.SetColumnSpan(buttons, 6);
            AddActionButton(buttons, "play", "Play candidate", 134, WorkbenchTheme.Cyan, true);
            AddActionButton(buttons, "stop", "Stop", 66, WorkbenchTheme.Pink, false);
            AddActionButton(buttons, "warm", "Warm cache", 109, WorkbenchTheme.Orange, false);
            AddActionButton(buttons, "build", "Build candidate", 133, WorkbenchTheme.Orange, false);
            AddActionButton(buttons, "benchmark", "Benchmark", 110, WorkbenchTheme.Cyan, false);
            AddActionButton(buttons, "cancel", "Cancel job", 96, WorkbenchTheme.Muted, false);
            return card;
        }

        private static ComboBox Combo(string[] values)
        {
            ComboBox box = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill,
                FlatStyle = FlatStyle.Flat, BackColor = WorkbenchTheme.Background, ForeColor = WorkbenchTheme.Text,
                Font = WorkbenchTheme.Body, Margin = new Padding(0, 0, 9, 0) };
            box.Items.AddRange(values);
            return box;
        }

        private void AddActionButton(Control parent, string action, string label, int width, Color accent, bool filled)
        {
            AccentButton b = new AccentButton(label) { Width = width, Height = 35, Accent = accent, Filled = filled, Margin = new Padding(0, 0, 7, 0) };
            b.Click += delegate { StartAction(action, SelectedOutboxId()); };
            parent.Controls.Add(b);
            actionButtons[action] = b;
        }

        private Control BuildDashboard()
        {
            TableLayoutPanel layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1,
                Margin = new Padding(0), BackColor = WorkbenchTheme.Background };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 64));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 36));
            dashboardTelemetry = new TelemetryCanvas { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 13, 0) };
            layout.Controls.Add(dashboardTelemetry, 0, 0);
            TableLayoutPanel scoreColumn = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 8,
                Margin = new Padding(0), BackColor = WorkbenchTheme.Background };
            scoreColumn.RowStyles.Add(new RowStyle(SizeType.Absolute, 33));
            scoreColumn.RowStyles.Add(new RowStyle(SizeType.Absolute, 183));
            scoreColumn.RowStyles.Add(new RowStyle(SizeType.Absolute, 108));
            scoreColumn.RowStyles.Add(new RowStyle(SizeType.Absolute, 108));
            scoreColumn.RowStyles.Add(new RowStyle(SizeType.Absolute, 104));
            scoreColumn.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
            scoreColumn.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
            scoreColumn.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.Controls.Add(scoreColumn, 1, 0);
            Label title = WorkbenchTheme.Label("PORTWATCH / PUBLISHED RANK", WorkbenchTheme.Bold, WorkbenchTheme.Text);
            title.Dock = DockStyle.Fill;
            scoreColumn.Controls.Add(title, 0, 0);
            localScore = new LocalGoalCard { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 0, 9) };
            upstreamScore = new ScoreCard("UPSTREAM", WorkbenchTheme.Cyan) { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 0, 9) };
            leaderScore = new ScoreCard("CURRENT ELIGIBLE LEADER", WorkbenchTheme.Orange) { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 0, 9) };
            scoreColumn.Controls.Add(localScore, 0, 1);
            scoreColumn.Controls.Add(upstreamScore, 0, 2);
            scoreColumn.Controls.Add(leaderScore, 0, 3);
            portInfo = WorkbenchTheme.Label("Fetching official PortWatch sources…\n\nPublished scores describe tested builds, not this session or commit.", WorkbenchTheme.Small, WorkbenchTheme.Muted);
            portInfo.Dock = DockStyle.Fill;
            scoreColumn.Controls.Add(portInfo, 0, 4);
            refreshPort = new AccentButton("Refresh PortWatch") { Dock = DockStyle.Fill, Margin = new Padding(0, 3, 0, 4) };
            refreshPort.Click += delegate { RefreshPortWatch(); };
            scoreColumn.Controls.Add(refreshPort, 0, 5);
            AccentButton open = new AccentButton("Open official Lab") { Dock = DockStyle.Fill, Margin = new Padding(0, 3, 0, 4), Accent = WorkbenchTheme.Pink };
            open.Click += delegate { OpenBridgeOrOfficial(); };
            scoreColumn.Controls.Add(open, 0, 6);
            return ScrollableContent(layout, 625);
        }

        private Control BuildTelemetryPage()
        {
            TableLayoutPanel panel = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = new Padding(0) };
            panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 61));
            panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 39));
            fullTelemetry = new TelemetryCanvas { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 13, 0) };
            panel.Controls.Add(fullTelemetry, 0, 0);
            CardPanel logs = new CardPanel { Dock = DockStyle.Fill, Margin = new Padding(0), Accent = WorkbenchTheme.Pink };
            Label title = WorkbenchTheme.Label("LIVE PORT LOG", WorkbenchTheme.Bold, WorkbenchTheme.Text);
            title.Height = 31; title.Dock = DockStyle.Top;
            fullLog = new RichTextBox { Dock = DockStyle.Fill, ReadOnly = true, BackColor = WorkbenchTheme.Card,
                ForeColor = WorkbenchTheme.Cyan, Font = WorkbenchTheme.Mono, BorderStyle = BorderStyle.None, DetectUrls = false,
                WordWrap = true, ScrollBars = RichTextBoxScrollBars.Vertical };
            logs.Controls.Add(fullLog); logs.Controls.Add(title);
            panel.Controls.Add(logs, 1, 0);
            return ScrollableContent(panel, 650);
        }

        private Control BuildBenchmarksPage()
        {
            TableLayoutPanel panel = PageTable(6);
            panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 37));
            panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 58));
            panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
            panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 43));
            panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 39));
            panel.Controls.Add(PageTitle("BENCHMARKS / ACTUAL RUN HISTORY"), 0, 0);
            Label note = WorkbenchTheme.Label("PortWatch Lab needs a prescribed 1440p-render → 4K-output run with frame generation off.\nThe controller must verify the actual effective settings and run evidence before an outbox item becomes eligible.",
                WorkbenchTheme.Body, WorkbenchTheme.Muted);
            note.Dock = DockStyle.Fill; panel.Controls.Add(note, 0, 1);
            labVerified = new CheckBox { Text = "I verified the prescribed Lab protocol for this run", Dock = DockStyle.Fill,
                ForeColor = WorkbenchTheme.Text, BackColor = Color.Transparent, Font = WorkbenchTheme.Body, AutoSize = false };
            tips.SetToolTip(labVerified, "Operator confirmation is only one input. It cannot certify resolution, frame generation state or benchmark evidence.");
            panel.Controls.Add(labVerified, 0, 2);
            FlowLayoutPanel actions = ActionRow();
            labProfileButton = new AccentButton("Select Lab profile") { Width = 158, Accent = WorkbenchTheme.Pink };
            labProfileButton.Click += delegate { ApplyPreset(3); };
            actions.Controls.Add(labProfileButton);
            benchmarkRunButton = new AccentButton("Run selected profile") { Width = 184, Accent = WorkbenchTheme.Cyan };
            benchmarkRunButton.Click += delegate { StartAction("benchmark", null); };
            actions.Controls.Add(benchmarkRunButton);
            tips.SetToolTip(benchmarkRunButton, "Uses the fixed controller. Results only appear after an actual completed run.");
            panel.Controls.Add(actions, 0, 3);
            historyGrid = Grid(new[] { "UTC", "Run / build", "Profile", "Native FPS", "Displayed FPS", "State" },
                new[] { 16f, 24f, 20f, 12f, 14f, 14f });
            panel.Controls.Add(historyGrid, 0, 4);
            FlowLayoutPanel bottom = ActionRow();
            AccentButton artifact = new AccentButton("Open artifact folder") { Width = 171 };
            artifact.Click += delegate { OpenSelectedArtifact(historyGrid); };
            bottom.Controls.Add(artifact);
            Label empty = WorkbenchTheme.Label("Only controller-recorded history is shown.", WorkbenchTheme.Small, WorkbenchTheme.Muted);
            empty.Size = new Size(360, 34); bottom.Controls.Add(empty);
            panel.Controls.Add(bottom, 0, 5);
            return panel;
        }

        private Control BuildOutboxPage()
        {
            TableLayoutPanel panel = PageTable(7);
            panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 37));
            panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 59));
            panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
            panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 43));
            panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 58));
            panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 41));
            panel.Controls.Add(PageTitle("PORTWATCH / SUBMISSION OUTBOX"), 0, 0);
            Label note = WorkbenchTheme.Label("Eligible builds can be nominated through the official Lab after sign-in and its level / trust checks.\nA queued item is not a submitted build. Published scores require PortWatch's own testing.",
                WorkbenchTheme.Body, WorkbenchTheme.Muted);
            note.Dock = DockStyle.Fill; panel.Controls.Add(note, 0, 1);
            autoSubmit = new CheckBox { Text = "Automatically submit eligible queued builds after sign-in", Checked = true,
                Dock = DockStyle.Fill, ForeColor = WorkbenchTheme.Text, Font = WorkbenchTheme.Body };
            autoSubmit.CheckedChanged += delegate
            {
                if (bridge != null) bridge.SetAutoSubmitEnabled(autoSubmit.Checked);
                if (autoSubmit.Checked) TryAutomaticNomination();
            };
            panel.Controls.Add(autoSubmit, 0, 2);
            FlowLayoutPanel actions = ActionRow();
            connectButton = new AccentButton("Connect official Lab") { Width = 184, Accent = WorkbenchTheme.Pink };
            connectButton.Click += delegate { OpenBridgeOrOfficial(); };
            submitButton = new AccentButton("Queue selected build") { Width = 182, Accent = WorkbenchTheme.Cyan };
            submitButton.Click += delegate { StartAction("submit", SelectedOutboxId()); };
            actions.Controls.Add(connectButton);
            actions.Controls.Add(submitButton);
            panel.Controls.Add(actions, 0, 3);
            bridgeInfo = WorkbenchTheme.Label("Submission connection is not open. Your durable outbox survives closing the launcher.",
                WorkbenchTheme.Small, WorkbenchTheme.Muted);
            bridgeInfo.Dock = DockStyle.Fill; panel.Controls.Add(bridgeInfo, 0, 4);
            outboxGrid = Grid(new[] { "Created UTC", "Build", "State", "Eligibility", "Message" },
                new[] { 16f, 22f, 15f, 16f, 31f });
            outboxGrid.SelectionChanged += delegate { UpdateActionStates(); };
            panel.Controls.Add(outboxGrid, 0, 5);
            FlowLayoutPanel bottom = ActionRow();
            AccentButton artifact = new AccentButton("Open outbox folder") { Width = 170 };
            artifact.Click += delegate { OpenSelectedArtifact(outboxGrid); };
            bottom.Controls.Add(artifact);
            panel.Controls.Add(bottom, 0, 6);
            return panel;
        }

        private Control BuildToolkitPage()
        {
            TableLayoutPanel panel = PageTable(4);
            panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 37));
            panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 72));
            panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 43));
            panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            panel.Controls.Add(PageTitle("PORTWATCH / TOOLKIT"), 0, 0);
            toolkitInfo = WorkbenchTheme.Label("Fetching the official toolkit registry…\nTools open their verified GitHub source. Installation and execution stay explicit.",
                WorkbenchTheme.Small, WorkbenchTheme.Muted);
            toolkitInfo.Dock = DockStyle.Fill;
            panel.Controls.Add(toolkitInfo, 0, 1);
            FlowLayoutPanel actions = ActionRow();
            AddActionButton(actions, "inventory", "Run inventory", 147, WorkbenchTheme.Cyan, false);
            AddActionButton(actions, "census", "Shader census", 147, WorkbenchTheme.Pink, false);
            AccentButton official = new AccentButton("Open official toolkit") { Width = 184 };
            official.Click += delegate { OpenExternal("https://portwatch-vi.xyz/#toolkit"); };
            actions.Controls.Add(official);
            panel.Controls.Add(actions, 0, 2);
            toolkitCards = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.LeftToRight,
                WrapContents = true, AutoScroll = true, BackColor = WorkbenchTheme.Background, Margin = new Padding(0) };
            toolkitCards.SizeChanged += delegate { ResizeToolkitCards(); };
            panel.Controls.Add(toolkitCards, 0, 3);
            return panel;
        }

        private static Control ScrollableContent(Control content, int minimumHeight)
        {
            Panel scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = WorkbenchTheme.Background, Margin = new Padding(0) };
            content.Dock = DockStyle.None;
            scroll.Controls.Add(content);
            scroll.SizeChanged += delegate
            {
                int scrollbar = scroll.VerticalScroll.Visible ? SystemInformation.VerticalScrollBarWidth : 0;
                content.SetBounds(0, 0, Math.Max(600, scroll.ClientSize.Width - scrollbar), Math.Max(minimumHeight, scroll.ClientSize.Height));
            };
            return scroll;
        }
        private static TableLayoutPanel PageTable(int rows)
        {
            return new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = rows,
                BackColor = WorkbenchTheme.Background, Margin = new Padding(0), Padding = new Padding(0) };
        }
        private static Control PageTitle(string text)
        {
            Label l = WorkbenchTheme.Label(text, WorkbenchTheme.Bold, WorkbenchTheme.Text);
            l.Dock = DockStyle.Fill; return l;
        }
        private static FlowLayoutPanel ActionRow()
        {
            return new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false, BackColor = Color.Transparent, Margin = new Padding(0) };
        }
        private static DataGridView Grid(string[] headings, float[] fillWeights)
        {
            DataGridView grid = new DataGridView { Dock = DockStyle.Fill, ReadOnly = true, AllowUserToAddRows = false,
                AllowUserToDeleteRows = false, AllowUserToOrderColumns = false, AutoGenerateColumns = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect, MultiSelect = false, RowHeadersVisible = false,
                BackgroundColor = WorkbenchTheme.Card, BorderStyle = BorderStyle.None, GridColor = WorkbenchTheme.Border,
                EnableHeadersVisualStyles = false, AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.None,
                Font = WorkbenchTheme.Small, Margin = new Padding(0, 0, 0, 6) };
            grid.ColumnHeadersDefaultCellStyle = new DataGridViewCellStyle { BackColor = WorkbenchTheme.CardTop, ForeColor = WorkbenchTheme.Muted,
                Font = WorkbenchTheme.Small, SelectionBackColor = WorkbenchTheme.CardTop, SelectionForeColor = WorkbenchTheme.Muted };
            grid.DefaultCellStyle = new DataGridViewCellStyle { BackColor = WorkbenchTheme.Card, ForeColor = WorkbenchTheme.Text,
                SelectionBackColor = Color.FromArgb(51, 47, 84), SelectionForeColor = WorkbenchTheme.Text, Padding = new Padding(6, 4, 6, 4) };
            grid.AlternatingRowsDefaultCellStyle.BackColor = Color.FromArgb(25, 27, 50);
            grid.ColumnHeadersHeight = 33;
            grid.RowTemplate.Height = 36;
            for (int i = 0; i < headings.Length; i++)
                grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = headings[i], Name = "c" + i,
                    AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, FillWeight = fillWeights[i], SortMode = DataGridViewColumnSortMode.NotSortable });
            return grid;
        }
        private void AddPage(string id, Control control)
        {
            control.Dock = DockStyle.Fill; control.Visible = false;
            pages.Add(id, control); pageHost.Controls.Add(control);
        }
        private void ShowPage(string id)
        {
            foreach (KeyValuePair<string, Control> item in pages) item.Value.Visible = item.Key == id;
            if (pages.ContainsKey(id)) pages[id].BringToFront();
            foreach (KeyValuePair<string, AccentButton> item in navButtons)
            {
                item.Value.Selected = item.Key == id;
                item.Value.Invalidate();
            }
        }

        private void ApplyPreset(int index)
        {
            settingProfile = true;
            try
            {
                preset.SelectedIndex = index;
                consoleBox.SelectedIndex = index == 1 || index == 3 ? 1 : 0;
                outputBox.SelectedIndex = index == 1 ? 1 : (index == 3 ? 2 : 0);
                dlssBox.SelectedIndex = index == 0 ? 0 : (index == 1 ? 1 : (index == 3 ? 2 : 3));
                fgBox.SelectedIndex = index < 2 ? 0 : 1;
                capBox.SelectedIndex = index == 3 ? 0 : 5;
                profileId = new[] { "performance", "balanced", "native", "portwatch-lab" }[index];
                if (labVerified != null) labVerified.Checked = false;
            }
            finally { settingProfile = false; }
            UpdatePresentation();
        }
        private void OnProfileEdited(object sender, EventArgs e)
        {
            if (settingProfile) return;
            settingProfile = true;
            preset.SelectedIndex = 4;
            profileId = "custom";
            settingProfile = false;
            if (labVerified != null) labVerified.Checked = false;
            UpdatePresentation();
        }
        private Dictionary<string, object> CurrentProfile()
        {
            int[] widths = { 1920, 2560, 3840 }, heights = { 1080, 1440, 2160 };
            int outputIndex = Math.Max(0, outputBox.SelectedIndex);
            int dlssIndex = Math.Max(0, dlssBox.SelectedIndex);
            string[] modes = { "performance", "balanced", "quality", "off" };
            double ratio = dlssIndex == 0 ? .5 : (dlssIndex == 1 ? .58 : (dlssIndex == 2 ? 2.0 / 3 : 1));
            object rw = dlssIndex == 3 ? null : (object)(int)Math.Round(widths[outputIndex] * ratio);
            object rh = dlssIndex == 3 ? null : (object)(int)Math.Round(heights[outputIndex] * ratio);
            bool fg = fgBox.SelectedIndex == 0;
            return new Dictionary<string, object> {
                { "id", profileId }, { "label", Convert.ToString(preset.SelectedItem) },
                { "console", consoleBox.SelectedIndex == 1 ? "series-x" : "series-s" },
                { "outputWidth", widths[outputIndex] }, { "outputHeight", heights[outputIndex] },
                { "renderWidth", rw }, { "renderHeight", rh }, { "dlssMode", modes[dlssIndex] },
                { "frameGenerationEnabled", fg }, { "frameGenerationMultiplier", fg ? 2 : 1 },
                { "frameCap", new[] { 0, 30, 40, 60, 90, 120 }[Math.Max(0, capBox.SelectedIndex)] }, { "labProtocolVerified", labVerified != null && labVerified.Checked }
            };
        }

        private void SetupPortWatch()
        {
            if (portWatch == null)
            {
                try { portWatch = new PortWatchClient(config.LocalRepository ?? "", config.UpstreamRepository ?? "readmet3xt-lab/foxhound"); }
                catch (Exception e) { if (portInfo != null) portInfo.Text = WorkbenchTheme.Clean(e.Message, 250); }
            }
            if (bridge == null && !String.IsNullOrWhiteSpace(config.WebViewSdkDirectory) &&
                !String.IsNullOrWhiteSpace(config.WebViewUserDataDirectory))
            {
                try
                {
                    bridge = new PortWatchBrowserBridge(config.WebViewSdkDirectory, config.WebViewUserDataDirectory,
                        config.WebViewCoreSha256, config.WebViewWinFormsSha256, config.WebViewLoaderSha256);
                    bridge.StatusChanged += OnBridgeStatus;
                    bridge.SetAutoSubmitEnabled(autoSubmit != null && autoSubmit.Checked);
                    if (!bridge.IsAvailable) bridgeInfo.Text = "Embedded Lab unavailable: " + bridge.UnavailableReason + " Use the official browser.";
                }
                catch (Exception e) { bridgeInfo.Text = "Official-browser fallback: " + WorkbenchTheme.Clean(e.Message, 240); }
            }
        }

        private void StartAction(string action, string outboxId, bool quiet = false)
        {
            string[] known = { "play", "stop", "warm", "build", "benchmark", "submit", "cancel", "status", "inventory", "census" };
            if (!known.Contains(action)) return;
            if (!config.IsValid) { SetActionMessage("Configuration: " + config.Error, true); return; }
            if (action != "status" && !IsAllowed(action))
            {
                SetActionMessage("The controller has not allowed " + action + " in the current session state. Reconcile status first.", true);
                return;
            }
            if (action == "submit" && String.IsNullOrEmpty(outboxId))
            {
                SetActionMessage("Select an eligible build in the submission outbox.", true);
                ShowPage("outbox");
                return;
            }
            if (action == "status" && pending.Values.Any(p => p.Action == "status" && !p.Accepted && !p.Completed &&
                (DateTime.UtcNow - p.CreatedUtc).TotalSeconds < 10))
                return;
            string id = Guid.NewGuid().ToString("N");
            try
            {
                string requestDirectory = Path.Combine(config.StateRoot, "requests");
                Directory.CreateDirectory(requestDirectory);
                string requestPath = Path.Combine(requestDirectory, id + ".json");
                Dictionary<string, object> request = new Dictionary<string, object> {
                    { "schemaVersion", 1 }, { "requestId", id }, { "createdUtc", DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture) },
                    { "action", action }, { "profile", CurrentProfile() },
                    { "autoSubmit", autoSubmit != null && autoSubmit.Checked }, { "outboxId", outboxId }
                };
                string content = new JavaScriptSerializer().Serialize(request);
                string temp = requestPath + ".tmp";
                File.WriteAllText(temp, content, new UTF8Encoding(false));
                File.Move(temp, requestPath);
                PendingRequest p = new PendingRequest { Id = id, Action = action, ReceiptPath = Path.Combine(requestDirectory, id + ".receipt.json"),
                    CreatedUtc = DateTime.UtcNow, State = "requested", Message = "Awaiting controller receipt.", Quiet = quiet };
                pending.Add(id, p);
                if (action == "status") nextIdleReconcileUtc = DateTime.UtcNow.AddSeconds(4);
                string executable = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "WindowsPowerShell\\v1.0\\powershell.exe");
                Process process = new Process();
                process.StartInfo = new ProcessStartInfo {
                    FileName = executable,
                    Arguments = "-NoProfile -File " + QuoteArgument(config.ControllerPath) + " -Action " + QuoteArgument(action) +
                        " -RequestPath " + QuoteArgument(requestPath) + " -ConfigPath " + QuoteArgument(config.ConfigPath),
                    WorkingDirectory = config.RepositoryRoot,
                    UseShellExecute = false, CreateNoWindow = true
                };
                process.EnableRaisingEvents = true;
                int generation = uiGeneration;
                process.Exited += delegate
                {
                    int code = -1;
                    try { code = process.ExitCode; } catch { }
                    try { process.Dispose(); } catch { }
                    if (code != 0)
                    {
                        int exitCode = code;
                        PostUi(generation, delegate
                        {
                            PendingRequest existing;
                            if (pending.TryGetValue(id, out existing) && !existing.Completed)
                                SetActionMessage("Controller " + action + " invocation exited (" + exitCode + "). Waiting for its receipt; ownership remains unresolved.", true);
                        });
                    }
                };
                if (!process.Start()) throw new InvalidOperationException("Windows did not start the configured controller.");
                if (!quiet) SetActionMessage(action == "status" ? "Reconciling controller ownership…" : "Requested " + action + " · awaiting controller acceptance.", false);
                UpdateActionStates();
            }
            catch (Exception e)
            {
                pending.Remove(id);
                SetActionMessage("Could not request " + action + ": " + WorkbenchTheme.Clean(e.Message, 300), true);
            }
        }

        internal static string QuoteArgument(string value)
        {
            if (value == null) value = "";
            StringBuilder result = new StringBuilder("\"");
            int slashes = 0;
            foreach (char c in value)
            {
                if (c == '\\') { slashes++; continue; }
                if (c == '"')
                {
                    result.Append('\\', slashes * 2 + 1);
                    result.Append('"');
                }
                else
                {
                    result.Append('\\', slashes);
                    result.Append(c);
                }
                slashes = 0;
            }
            result.Append('\\', slashes * 2);
            result.Append('"');
            return result.ToString();
        }

        private void EvaluateLocalProgressIfDue()
        {
            if (closing || !config.IsValid || String.IsNullOrEmpty(config.LocalProgressInputPath) ||
                DateTime.UtcNow < nextLocalProgressUtc || Interlocked.Exchange(ref progressEvalBusy, 1) != 0) return;
            nextLocalProgressUtc = DateTime.UtcNow.AddSeconds(5);
            int generation = uiGeneration, sequence = ++progressEvalSequence;
            string inputPath = config.LocalProgressInputPath;
            string[] roots = config.LocalProgressEvidenceRoots.ToArray();
            ThreadPool.QueueUserWorkItem(delegate
            {
                Dictionary<string, object> calculated;
                try
                {
                    string input = LocalGoalCard.ReadBoundedText(inputPath, 1048576);
                    LocalProgressSnapshot snapshot = LocalProgressCalculator.EvaluateJson(input, roots);
                    string output = LocalProgressCalculator.SerializeSnapshot(snapshot);
                    calculated = JsonValue.Bag(new JavaScriptSerializer().DeserializeObject(output));
                }
                catch (Exception e)
                {
                    // Never resurrect an older file snapshot when the configured evidence calculation fails.
                    calculated = LocalGoalCard.Unavailable("Evidence calculation unavailable: " + WorkbenchTheme.Clean(e.Message, 240));
                }
                Interlocked.Exchange(ref progressEvalBusy, 0);
                PostUi(generation, delegate
                {
                    if (sequence != progressEvalSequence) return;
                    calculatedProgressCache = calculated;
                    PollStatus();
                });
            });
        }

        private void MaintainIdleStatus()
        {
            if (closing || !config.IsValid || status == null || DateTime.UtcNow < nextIdleReconcileUtc) return;
            if (status.GameOwned || status.CanStop || status.CanCancel) return;
            string state = status.State.ToLowerInvariant();
            bool knownIdle = state == "idle" || state == "complete" || state == "stopped";
            if (!knownIdle || pending.Values.Any(p => !p.Completed && p.CreatedUtc > lastSuccessfulReconcileRequestedUtc)) return;
            // This only asks the controller to recheck ownership/mutex. It does not refresh any metric value in the UI.
            StartAction("status", null, true);
        }

        private void PollStatus()
        {
            if (closing || !config.IsValid || Interlocked.Exchange(ref statusReadBusy, 1) != 0) return;
            string statusPath = config.StatusPath;
            string progressPath = config.LocalProgressPath;
            string subjectPath = config.LocalProgressSubjectPath;
            string stateRoot = config.StateRoot;
            string profileProofRoot = config.ProfileProofRoot;
            bool evaluateInput = !String.IsNullOrEmpty(config.LocalProgressInputPath);
            Dictionary<string, object> calculated = calculatedProgressCache == null ? null : JsonValue.Bag(calculatedProgressCache);
            PendingRequest[] requests = pending.Values.Where(p => !p.Completed).ToArray();
            int generation = uiGeneration;
            ThreadPool.QueueUserWorkItem(delegate
            {
                TelemetryStatus read = null;
                string readError = "";
                List<KeyValuePair<string, Dictionary<string, object>>> receipts = new List<KeyValuePair<string, Dictionary<string, object>>>();
                try
                {
                    read = TelemetryStatus.Parse(JsonValue.ReadFile(statusPath, 2097152));
                    if (evaluateInput)
                        read.LocalProgress = calculated ?? LocalGoalCard.Unavailable("Waiting for the background evidence calculation.");
                    else if (read.LocalProgress.Count == 0 && !String.IsNullOrEmpty(progressPath))
                    {
                        try { read.LocalProgress = JsonValue.ReadFile(progressPath, 1048576); }
                        catch (Exception e) { read.LocalProgress = LocalGoalCard.Unavailable("Calculated snapshot unavailable: " + WorkbenchTheme.Clean(e.Message, 160)); }
                    }
                    LocalGoalCard.ResolveReceiptSubject(read, stateRoot, subjectPath, profileProofRoot);
                    read.LocalProgress = LocalGoalCard.BindToSubject(read.LocalProgress, read);
                }
                catch (Exception e) { readError = WorkbenchTheme.Clean(e.Message, 240); }
                foreach (PendingRequest request in requests)
                {
                    try
                    {
                        if (File.Exists(request.ReceiptPath))
                        {
                            Dictionary<string, object> receipt = JsonValue.ReadFile(request.ReceiptPath, 262144);
                            if (ControllerReceipt.IsFor(receipt, request.Id, request.Action))
                                receipts.Add(new KeyValuePair<string, Dictionary<string, object>>(request.Id, receipt));
                        }
                    }
                    catch { /* An atomic replacement or incomplete receipt is retried next tick. */ }
                }
                Interlocked.Exchange(ref statusReadBusy, 0);
                PostUi(generation, delegate
                {
                    if (read != null && (status == null || !status.UpdatedUtc.HasValue ||
                        (read.UpdatedUtc.HasValue && read.UpdatedUtc.Value >= status.UpdatedUtc.Value))) status = read;
                    statusReadError = readError;
                    foreach (KeyValuePair<string, Dictionary<string, object>> row in receipts)
                    {
                        PendingRequest p;
                        if (!pending.TryGetValue(row.Key, out p)) continue;
                        bool wasComplete = p.Completed;
                        p.Accepted = JsonValue.Bool(row.Value, "accepted");
                        p.Completed = JsonValue.Bool(row.Value, "completed");
                        p.State = WorkbenchTheme.Clean(JsonValue.String(row.Value, "state", "unknown"), 70);
                        p.Message = WorkbenchTheme.Clean(JsonValue.String(row.Value, "message", ""), 500);
                        p.Error = WorkbenchTheme.Clean(JsonValue.String(row.Value, "error", ""), 500);
                        if (p.Action == "status" && p.Accepted && p.Completed && String.IsNullOrEmpty(p.Error))
                            lastSuccessfulReconcileRequestedUtc = p.CreatedUtc;
                        if (p.Completed && !wasComplete && (!p.Quiet || !String.IsNullOrEmpty(p.Error)))
                            SetActionMessage(p.Action + " · " + p.State + (String.IsNullOrEmpty(p.Error) ? " · " + p.Message : " · " + p.Error), !String.IsNullOrEmpty(p.Error));
                    }
                    UpdatePresentation();
                    TryAutomaticNomination();
                });
            });
        }

        private void UpdatePresentation()
        {
            if (closing || header == null) return;
            bool fresh = status != null && status.IsFresh(DateTime.UtcNow);
            bool liveMetrics = fresh && status.GameOwned;
            string displayState = !config.IsValid ? "CONFIGURATION NEEDED" : (status == null ? "CONNECTING" :
                (fresh ? status.State.ToUpperInvariant() : "STALE / RECONCILE"));
            header.StateText = displayState;
            header.StateColor = !config.IsValid || !fresh ? WorkbenchTheme.Orange :
                (status.GameOwned ? WorkbenchTheme.Cyan : WorkbenchTheme.Green);
            header.BuildText = status == null ? "Candidate / waiting for controller" : status.CandidateLabel + " · " + WorkbenchTheme.ShortCommit(status.CandidateCommit);
            header.Invalidate();
            candidateInfo.Text = "CANDIDATE\n" + (status == null ? "Waiting for controller" : status.CandidateLabel + "\n" + WorkbenchTheme.ShortCommit(status.CandidateCommit)) +
                "\n\nUPSTREAM\n" + WorkbenchTheme.ShortCommit(status == null || String.IsNullOrEmpty(status.UpstreamCommit) ? config.UpstreamCommit : status.UpstreamCommit);
            string message;
            if (!config.IsValid) message = "Configuration needed: " + config.Error;
            else if (!fresh) message = status == null ? "Waiting for controller status. " + statusReadError : "Telemetry is stale; ownership has not been reclassified. Reconcile status. " + statusReadError;
            else if (!String.IsNullOrEmpty(status.Error)) message = status.Error;
            else message = status.Message;
            if (fresh && status.ProgressPercent.HasValue)
                message = Math.Max(0, Math.Min(100, status.ProgressPercent.Value)).ToString("0", CultureInfo.InvariantCulture) + "% · " + message;
            PendingRequest unanswered = pending.Values.Where(p => !p.Accepted && !p.Completed && p.CreatedUtc > lastSuccessfulReconcileRequestedUtc)
                .OrderByDescending(p => p.CreatedUtc).FirstOrDefault();
            if (unanswered != null)
            {
                int seconds = (int)(DateTime.UtcNow - unanswered.CreatedUtc).TotalSeconds;
                message = "Awaiting " + unanswered.Action + " receipt" + (seconds > 10 ? " (" + seconds + "s; state remains unresolved)" : "") + ". " + message;
            }
            sessionMessage.Text = WorkbenchTheme.Clean(message, 950);
            sessionMessage.ForeColor = !fresh || !String.IsNullOrEmpty(status == null ? "" : status.Error) ? WorkbenchTheme.Orange : WorkbenchTheme.Muted;
            localScore.Progress = status == null ? null : status.LocalProgress;
            localScore.Invalidate();
            tips.SetToolTip(localScore, LocalGoalCard.Describe(localScore.Progress));
            SetCanvas(dashboardTelemetry, liveMetrics, fresh);
            SetCanvas(fullTelemetry, liveMetrics, fresh);
            if (pinned != null && !pinned.IsDisposed) SetCanvas(pinned.Canvas, liveMetrics, fresh);
            if (status != null)
            {
                UpdateTables();
                UpdateLog();
            }
            UpdateActionStates();
        }

        private void SetCanvas(TelemetryCanvas canvas, bool liveMetrics, bool heartbeatFresh)
        {
            if (canvas == null) return;
            canvas.Status = status;
            canvas.Fresh = liveMetrics;
            canvas.WaitingMessage = !heartbeatFresh ? "Waiting for fresh telemetry" :
                (status != null && !status.GameOwned ? "No managed game session" : "Telemetry unavailable");
            canvas.Invalidate();
        }

        private bool IsAllowed(string action)
        {
            if (!config.IsValid) return false;
            bool duplicateSafety = (action == "stop" || action == "cancel") && pending.Values.Any(p =>
                p.Action == action && !p.Accepted && !p.Completed && p.CreatedUtc > lastSuccessfulReconcileRequestedUtc);
            return ControllerPermission.IsAllowed(action, status, DateTime.UtcNow, HasUnacknowledgedAction(), duplicateSafety);
        }

        private bool HasUnacknowledgedAction()
        {
            return pending.Values.Any(p => !p.Accepted && !p.Completed && p.Action != "status" &&
                p.CreatedUtc > lastSuccessfulReconcileRequestedUtc);
        }
        private void UpdateActionStates()
        {
            if (closing) return;
            foreach (KeyValuePair<string, AccentButton> item in actionButtons) item.Value.Enabled = IsAllowed(item.Key);
            if (reconcile != null) reconcile.Enabled = !pending.Values.Any(p => p.Action == "status" && !p.Accepted && !p.Completed &&
                (DateTime.UtcNow - p.CreatedUtc).TotalSeconds < 10);
            bool edit = config.IsValid && status != null && status.IsFresh(DateTime.UtcNow) && !status.GameOwned &&
                !HasUnacknowledgedAction();
            if (preset != null)
            {
                preset.Enabled = consoleBox.Enabled = outputBox.Enabled = dlssBox.Enabled = fgBox.Enabled = capBox.Enabled = edit;
            }
            if (labVerified != null) labVerified.Enabled = edit;
            if (labProfileButton != null) labProfileButton.Enabled = edit;
            if (benchmarkRunButton != null) benchmarkRunButton.Enabled = IsAllowed("benchmark");
            if (submitButton != null)
            {
                Dictionary<string, object> selected = SelectedRow(outboxGrid);
                submitButton.Enabled = IsAllowed("submit") && selected != null && JsonValue.Bool(selected, "eligible");
            }
            if (refreshPort != null) refreshPort.Enabled = fetchBusy == 0 && portWatch != null;
        }

        private void UpdateTables()
        {
            JavaScriptSerializer serializer = new JavaScriptSerializer();
            string historyNow = serializer.Serialize(status.History);
            if (historyNow != historySignature)
            {
                historySignature = historyNow;
                historyGrid.Rows.Clear();
                foreach (Dictionary<string, object> row in status.History)
                {
                    int index = historyGrid.Rows.Add(UtcText(JsonValue.Date(row, "utc")), JsonValue.String(row, "label", ""),
                        JsonValue.String(row, "profile", ""), WorkbenchTheme.NumberText(JsonValue.NonNegative(row, "nativeFps"), "0.0"),
                        WorkbenchTheme.NumberText(JsonValue.NonNegative(row, "vendorShownFps"), "0.0"), JsonValue.String(row, "state", ""));
                    historyGrid.Rows[index].Tag = row;
                }
            }
            string outboxNow = serializer.Serialize(status.Outbox);
            if (outboxNow != outboxSignature)
            {
                outboxSignature = outboxNow;
                string selectedId = SelectedOutboxId();
                outboxGrid.Rows.Clear();
                foreach (Dictionary<string, object> row in status.Outbox)
                {
                    int index = outboxGrid.Rows.Add(UtcText(JsonValue.Date(row, "createdUtc")), JsonValue.String(row, "label", ""),
                        JsonValue.String(row, "state", ""), JsonValue.Bool(row, "eligible") ? "Controller-qualified" : "Needs verification",
                        JsonValue.String(row, "message", ""));
                    outboxGrid.Rows[index].Tag = row;
                    if (JsonValue.String(row, "id", "") == selectedId) outboxGrid.Rows[index].Selected = true;
                }
            }
        }

        private void UpdateLog()
        {
            string signature = new JavaScriptSerializer().Serialize(status.Logs);
            if (signature == logSignature) return;
            logSignature = signature;
            fullLog.SuspendLayout();
            fullLog.Clear();
            foreach (Dictionary<string, object> row in status.Logs)
            {
                string level = JsonValue.String(row, "level", "info").ToLowerInvariant();
                fullLog.SelectionColor = level.Contains("error") ? WorkbenchTheme.Red :
                    (level.Contains("warn") ? WorkbenchTheme.Orange : (level.Contains("success") ? WorkbenchTheme.Green : WorkbenchTheme.Cyan));
                fullLog.AppendText(UtcText(JsonValue.Date(row, "utc")) + "  " + level.ToUpperInvariant() + Environment.NewLine +
                    WorkbenchTheme.Clean(JsonValue.String(row, "message", ""), 800) + Environment.NewLine + Environment.NewLine);
            }
            fullLog.SelectionStart = fullLog.TextLength;
            fullLog.ScrollToCaret();
            fullLog.ResumeLayout();
        }

        private void RefreshPortWatch()
        {
            if (closing || portWatch == null || Interlocked.Exchange(ref fetchBusy, 1) != 0) return;
            nextPortWatchUtc = DateTime.UtcNow.AddSeconds(60);
            int generation = uiGeneration;
            PortWatchClient client = portWatch;
            UpdateActionStates();
            ThreadPool.QueueUserWorkItem(delegate
            {
                PortWatchSnapshot snapshot = null;
                string error = null;
                try { snapshot = client.Fetch(networkCancellation.Token); }
                catch (OperationCanceledException) { }
                catch (Exception e) { error = WorkbenchTheme.Clean(e.Message, 300); }
                Interlocked.Exchange(ref fetchBusy, 0);
                PostUi(generation, delegate
                {
                    if (snapshot != null)
                    {
                        portSnapshot = snapshot;
                        nextPortWatchUtc = snapshot.NextRefreshUtc.HasValue && snapshot.NextRefreshUtc.Value > DateTime.UtcNow
                            ? snapshot.NextRefreshUtc.Value : DateTime.UtcNow.AddSeconds(60);
                        localScore.CommunityEntry = snapshot.Local;
                        upstreamScore.Entry = snapshot.Upstream;
                        leaderScore.Entry = snapshot.Leader;
                        localScore.Invalidate(); upstreamScore.Invalidate(); leaderScore.Invalidate();
                        portInfo.Text = (snapshot.IsStale ? "Cached / stale · " : "") + WorkbenchTheme.Clean(snapshot.StatusMessage, 150) +
                            "\nPublished " + UtcText(snapshot.PublishedUtc) + "\nChecked " + UtcText(snapshot.CheckedUtc) +
                            "\nScores describe tested builds, not this session / commit.";
                        portInfo.ForeColor = snapshot.IsStale ? WorkbenchTheme.Orange : WorkbenchTheme.Muted;
                        RenderToolkit(snapshot);
                    }
                    else if (!String.IsNullOrEmpty(error))
                    {
                        portInfo.Text = "PortWatch refresh failed: " + error + "\nPrevious published data remains unchanged.";
                        portInfo.ForeColor = WorkbenchTheme.Orange;
                    }
                    UpdateActionStates();
                });
            });
        }

        private void RenderToolkit(PortWatchSnapshot snapshot)
        {
            toolkitInfo.Text = WorkbenchTheme.Clean(snapshot.ToolkitStatusMessage, 240) +
                "\nPublished " + UtcText(snapshot.ToolkitPublishedUtc) + " · checked " + UtcText(snapshot.ToolkitLastSuccessfulFetchUtc) +
                "\nOfficial registry links open GitHub documentation. Local tool actions require controller support.";
            toolkitInfo.ForeColor = snapshot.ToolkitIsStale ? WorkbenchTheme.Orange : WorkbenchTheme.Muted;
            toolkitCards.SuspendLayout();
            while (toolkitCards.Controls.Count > 0) toolkitCards.Controls[0].Dispose();
            foreach (PortWatchToolkitEntry entry in snapshot.Toolkits ?? new PortWatchToolkitEntry[0])
            {
                PortWatchToolkitEntry item = entry;
                CardPanel card = new CardPanel { Height = 184, Width = 460, Margin = new Padding(0, 0, 12, 12), Accent = WorkbenchTheme.Cyan, Padding = new Padding(14, 10, 12, 10) };
                Label name = WorkbenchTheme.Label(WorkbenchTheme.Clean(item.Name, 120) + "  /  " + WorkbenchTheme.Clean(item.Kind, 60), WorkbenchTheme.Bold, WorkbenchTheme.Text);
                name.Dock = DockStyle.Top; name.Height = 28;
                Label description = WorkbenchTheme.Label(WorkbenchTheme.Clean(item.Description, 420), WorkbenchTheme.Small, WorkbenchTheme.Muted);
                description.Dock = DockStyle.Top; description.Height = 50; description.AutoEllipsis = true;
                Label metadata = WorkbenchTheme.Label("GitHub · " + (item.Stars.HasValue ? item.Stars.Value.ToString("N0") + " stars" : "stars N/A") +
                    " · " + (item.Forks.HasValue ? item.Forks.Value.ToString("N0") + " forks" : "forks N/A") +
                    "\nLast push " + UtcText(item.LastPushUtc), WorkbenchTheme.Tiny, WorkbenchTheme.Muted);
                metadata.Dock = DockStyle.Top; metadata.Height = 39;
                AccentButton docs = new AccentButton("Open source / docs") { Width = 178, Height = 31, Dock = DockStyle.Bottom };
                docs.Click += delegate { OpenExternal(item.RepositoryUrl); };
                card.Controls.Add(docs); card.Controls.Add(metadata); card.Controls.Add(description); card.Controls.Add(name);
                toolkitCards.Controls.Add(card);
            }
            ResizeToolkitCards();
            toolkitCards.ResumeLayout();
        }
        private void ResizeToolkitCards()
        {
            if (toolkitCards == null) return;
            int available = Math.Max(260, toolkitCards.ClientSize.Width - 22);
            int columns = available >= 830 ? 2 : 1;
            int width = available / columns - 12;
            foreach (Control card in toolkitCards.Controls) card.Width = width;
        }

        private void TryAutomaticNomination()
        {
            if (closing || autoSubmit == null || !autoSubmit.Checked || status == null || !status.IsFresh(DateTime.UtcNow) ||
                bridge == null || !bridge.IsAvailable || portWatch == null || nominationBusy != 0 || !String.IsNullOrEmpty(queuedOutboxPath)) return;
            foreach (Dictionary<string, object> row in status.Outbox)
            {
                string state = JsonValue.String(row, "state", "").ToLowerInvariant();
                if (!JsonValue.Bool(row, "eligible") || !(state == "queued" || state == "ready" || state == "sign-in-required" || state == "level-gated")) continue;
                string path = JsonValue.String(row, "artifactPath", "");
                string qualifiedHash = JsonValue.String(row, "payloadSha256", "");
                if (!Regex.IsMatch(qualifiedHash, "^[a-fA-F0-9]{64}$")) continue;
                if (!IsManagedArtifact(path) || queuedNominationPaths.Contains(path)) continue;
                DateTime retryAt;
                if (nominationRetryUtc.TryGetValue(path, out retryAt) && retryAt > DateTime.UtcNow) continue;
                if (File.Exists(path + ".attempt.json") || File.Exists(path + ".result.json"))
                {
                    queuedNominationPaths.Add(path);
                    bridgeInfo.Text = "An existing submission attempt/result prevents automatic replay. Review the outbox receipt for its actual outcome.";
                    continue;
                }
                QueueNomination(row, path);
                break;
            }
        }

        private void QueueNomination(Dictionary<string, object> row, string path)
        {
            if (Interlocked.Exchange(ref nominationBusy, 1) != 0) return;
            queuedNominationPaths.Add(path);
            queuedOutboxPath = path;
            int generation = uiGeneration;
            string repository = config.LocalRepository;
            PortWatchClient client = portWatch;
            bridgeInfo.Text = "Verifying the queued repository against public GitHub metadata…";
            ThreadPool.QueueUserWorkItem(delegate
            {
                PortWatchNominationDraft draft = null;
                string error = null;
                try
                {
                    draft = PortWatchClient.LoadNominationOutbox(path, repository);
                    draft = client.VerifyNominationDraft(draft, networkCancellation.Token);
                }
                catch (OperationCanceledException) { }
                catch (Exception e) { error = WorkbenchTheme.Clean(e.Message, 330); }
                Interlocked.Exchange(ref nominationBusy, 0);
                PostUi(generation, delegate
                {
                    if (draft == null)
                    {
                        queuedOutboxPath = null;
                        queuedNominationPaths.Remove(path);
                        nominationRetryUtc[path] = DateTime.UtcNow.AddSeconds(60);
                        bridgeInfo.Text = "Nomination verification unavailable: " + (error ?? "cancelled") + ". The item stays queued; public verification can retry.";
                        return;
                    }
                    bool stillQualified = status != null && status.IsFresh(DateTime.UtcNow) && status.Outbox.Any(r =>
                        JsonValue.Bool(r, "eligible") && String.Equals(JsonValue.String(r, "artifactPath", ""), path, StringComparison.OrdinalIgnoreCase) &&
                        String.Equals(JsonValue.String(r, "payloadSha256", ""), draft.PayloadSha256, StringComparison.OrdinalIgnoreCase));
                    if (!stillQualified || !autoSubmit.Checked || bridge == null || !bridge.IsAvailable)
                    {
                        queuedOutboxPath = null;
                        queuedNominationPaths.Remove(path);
                        nominationRetryUtc[path] = DateTime.UtcNow.AddSeconds(10);
                        bridgeInfo.Text = "Submission remains queued until current controller qualification and auto-submit are both available.";
                        return;
                    }
                    try
                    {
                        bridge.SetAutoSubmitEnabled(autoSubmit.Checked);
                        bridge.QueueNomination(draft, path, true);
                    }
                    catch (Exception e)
                    {
                        queuedOutboxPath = null;
                        if (!File.Exists(path + ".attempt.json") && !File.Exists(path + ".result.json"))
                        {
                            queuedNominationPaths.Remove(path);
                            nominationRetryUtc[path] = DateTime.UtcNow.AddSeconds(60);
                        }
                        bridgeInfo.Text = "Submission remains queued: " + WorkbenchTheme.Clean(e.Message, 300);
                    }
                });
            });
        }

        private void OnBridgeStatus(object sender, PortWatchBridgeStatusEventArgs e)
        {
            int generation = uiGeneration;
            PostUi(generation, delegate
            {
                bridgeInfo.Text = e.State + " · " + WorkbenchTheme.Clean(e.Message, 520) +
                    (!String.IsNullOrEmpty(e.BuildId) ? " · build " + WorkbenchTheme.Clean(e.BuildId, 80) : "");
                bridgeInfo.ForeColor = e.OutcomeUncertain || e.State == "trusted-level2-needed" || e.State == "not-member" ? WorkbenchTheme.Orange :
                    (e.State == "submitted" ? WorkbenchTheme.Green : WorkbenchTheme.Muted);
                if (e.NeedsRepositoryRecheck && !e.PostAttempted && !String.IsNullOrEmpty(queuedOutboxPath))
                {
                    queuedNominationPaths.Remove(queuedOutboxPath);
                    queuedOutboxPath = null;
                    TryAutomaticNomination();
                }
                else if (e.State == "submitted" || e.State == "already-listed" || e.State == "rejected" ||
                    e.State == "rate-limited" || e.OutcomeUncertain)
                {
                    queuedOutboxPath = null;
                    // Any durable attempt/result remains a permanent automatic replay barrier.
                    TryAutomaticNomination();
                }
            });
        }
        private void OpenBridgeOrOfficial()
        {
            if (bridge != null && bridge.IsAvailable)
            {
                try
                {
                    if (!bridge.HasQueuedNomination && !String.IsNullOrEmpty(queuedOutboxPath))
                    {
                        string previous = queuedOutboxPath;
                        queuedOutboxPath = null;
                        if (!File.Exists(previous + ".attempt.json") && !File.Exists(previous + ".result.json"))
                        {
                            queuedNominationPaths.Remove(previous);
                            nominationRetryUtc.Remove(previous);
                        }
                    }
                    bridge.SetAutoSubmitEnabled(autoSubmit != null && autoSubmit.Checked);
                    bridge.Show(this);
                    TryAutomaticNomination();
                    return;
                }
                catch (Exception e) { bridgeInfo.Text = "Official-browser fallback: " + WorkbenchTheme.Clean(e.Message, 240); }
            }
            OpenExternal("https://portwatch-vi.xyz/lab/");
            bridgeInfo.Text = "Opened the official Lab. The durable outbox remains queued until an authenticated submission result is recorded.";
        }

        private void TogglePinnedTelemetry()
        {
            if (pinned != null && !pinned.IsDisposed) { pinned.Close(); return; }
            pinned = new PinnedTelemetryForm();
            Rectangle area = Screen.FromControl(this).WorkingArea;
            pinned.Location = new Point(Math.Max(area.Left, area.Right - pinned.Width - 18), area.Top + 20);
            pinned.FormClosed += delegate { pinned = null; pinButton.Text = "Pin telemetry"; };
            pinButton.Text = "Close pinned panel";
            pinned.Show();
            UpdatePresentation();
        }
        private void SetActionMessage(string message, bool error)
        {
            lastActionMessage = WorkbenchTheme.Clean(message, 800);
            if (bottomStatus != null)
            {
                bottomStatus.Text = lastActionMessage + "  ·  Closing this window leaves the managed session running.";
                bottomStatus.ForeColor = error ? WorkbenchTheme.Orange : WorkbenchTheme.Muted;
            }
        }

        private static Dictionary<string, object> SelectedRow(DataGridView grid)
        {
            return grid != null && grid.SelectedRows.Count > 0 ? grid.SelectedRows[0].Tag as Dictionary<string, object> : null;
        }
        private string SelectedOutboxId()
        {
            Dictionary<string, object> row = SelectedRow(outboxGrid);
            return row == null ? null : JsonValue.String(row, "id", null);
        }
        private bool IsManagedArtifact(string path)
        {
            if (!config.IsValid || String.IsNullOrWhiteSpace(path) || !Path.IsPathRooted(path)) return false;
            try
            {
                string root = Path.GetFullPath(config.StateRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
                string full = Path.GetFullPath(path);
                return full.StartsWith(root, StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }
        private void OpenSelectedArtifact(DataGridView grid)
        {
            Dictionary<string, object> row = SelectedRow(grid);
            string path = row == null ? "" : JsonValue.String(row, "artifactPath", "");
            if (!IsManagedArtifact(path) || (!File.Exists(path) && !Directory.Exists(path)))
            {
                SetActionMessage("Select a controller-recorded artifact inside this workbench's state folder.", true);
                return;
            }
            try
            {
                string folder = Directory.Exists(path) ? path : Path.GetDirectoryName(path);
                Process.Start(new ProcessStartInfo { FileName = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"),
                    Arguments = QuoteArgument(folder), UseShellExecute = false });
            }
            catch (Exception e) { SetActionMessage("Could not open the artifact folder: " + WorkbenchTheme.Clean(e.Message, 220), true); }
        }
        private void OpenExternal(string url)
        {
            Uri uri;
            if (!Uri.TryCreate(url, UriKind.Absolute, out uri) || uri.Scheme != Uri.UriSchemeHttps ||
                !(String.Equals(uri.Host, "portwatch-vi.xyz", StringComparison.OrdinalIgnoreCase) ||
                  String.Equals(uri.Host, "github.com", StringComparison.OrdinalIgnoreCase)) ||
                !String.IsNullOrEmpty(uri.UserInfo) || !uri.IsDefaultPort)
            {
                SetActionMessage("The external link is not an allowed official HTTPS source.", true);
                return;
            }
            try { Process.Start(new ProcessStartInfo { FileName = uri.AbsoluteUri, UseShellExecute = true }); }
            catch (Exception e) { SetActionMessage("Could not open the official link: " + WorkbenchTheme.Clean(e.Message, 220), true); }
        }
        private static string UtcText(DateTime? value)
        {
            return value.HasValue ? value.Value.ToUniversalTime().ToString("MM-dd HH:mm:ss 'UTC'", CultureInfo.InvariantCulture) : "not reported";
        }
        private void PostUi(int generation, Action action)
        {
            if (closing || generation != uiGeneration || IsDisposed || Disposing || !IsHandleCreated) return;
            try
            {
                BeginInvoke((MethodInvoker)delegate
                {
                    if (!closing && generation == uiGeneration && !IsDisposed && !Disposing) action();
                });
            }
            catch (InvalidOperationException) { }
        }
        private void OnClosing(object sender, FormClosingEventArgs e)
        {
            closing = true;
            uiGeneration++;
            timer.Stop();
            networkCancellation.Cancel();
            if (pinned != null && !pinned.IsDisposed) pinned.Close();
            if (bridge != null) { bridge.StatusChanged -= OnBridgeStatus; bridge.Dispose(); }
            if (portWatch != null) portWatch.Dispose();
            // No stop/cancel action, process kill, wait, request deletion or receipt deletion belongs here.
        }
    }
}

namespace PortWatchWorkbench
{
    internal static class ControllerReceipt
    {
        internal static bool IsFor(Dictionary<string, object> receipt, string requestId, string action)
        {
            return JsonValue.Number(receipt, "schemaVersion") == 1 &&
                String.Equals(JsonValue.String(receipt, "requestId", ""), requestId, StringComparison.Ordinal) &&
                String.Equals(JsonValue.String(receipt, "action", ""), action, StringComparison.OrdinalIgnoreCase);
        }
    }

    internal static class ControllerPermission
    {
        internal static bool IsAllowed(string action, TelemetryStatus status, DateTime now, bool unacknowledgedAction, bool duplicateSafety)
        {
            if (status == null || !status.IsFresh(now) || !status.AllowedActions.Contains(action)) return false;
            if (unacknowledgedAction && action != "status" && action != "stop" && action != "cancel") return false;
            if (duplicateSafety) return false;
            if (action == "stop") return status.GameOwned && status.CanStop;
            if (action == "cancel") return status.CanCancel;
            if (action == "play" || action == "warm" || action == "build" || action == "benchmark") return !status.GameOwned;
            return true;
        }
    }

    // Pure contract checks. Invoked explicitly before any Forms, controller, network or browser initialization.
    internal static class WorkbenchContractChecks
    {
        internal static int Run(string outputPath)
        {
            List<string> passed = new List<string>();
            List<string> failed = new List<string>();
            Check("nullable_native_and_vendor_fps_are_independent", delegate
            {
                TelemetryStatus s = Parse("{\"schemaVersion\":1,\"nativeFps\":null,\"vendorShownFps\":60,\"onePercentLowFps\":null}");
                Require(!s.NativeFps.HasValue && s.VendorShownFps == 60 && !s.OnePercentLowFps.HasValue, "Unknown measurements must not become zero or inherit FG.");
                s = Parse("{\"schemaVersion\":1,\"nativeFps\":0,\"vendorShownFps\":0}");
                Require(s.NativeFps == 0 && s.VendorShownFps == 0, "Actual numeric zero remains valid.");
            }, passed, failed);
            Check("freshness_expires_and_future_time_does_not_claim_live", delegate
            {
                DateTime now = new DateTime(2026, 1, 1, 0, 0, 10, DateTimeKind.Utc);
                TelemetryStatus s = new TelemetryStatus { UpdatedUtc = now.AddSeconds(-5) };
                Require(s.IsFresh(now), "Five seconds is still within the contract.");
                s.UpdatedUtc = now.AddMilliseconds(-5001);
                Require(!s.IsFresh(now), "Older than five seconds must be stale.");
                s.UpdatedUtc = now.AddSeconds(3);
                Require(!s.IsFresh(now), "Unexpected future heartbeat must not claim live.");
            }, passed, failed);
            Check("unknown_logical_cpu_values_keep_their_indices", delegate
            {
                TelemetryStatus s = Parse("{\"schemaVersion\":1,\"gfxMetrics\":{\"logicalCpuPercent\":[null,25,\"bad\",75,101]}}");
                Require(s.LogicalCpuPercent.Length == 5 && Double.IsNaN(s.LogicalCpuPercent[0]) &&
                    s.LogicalCpuPercent[1] == 25 && Double.IsNaN(s.LogicalCpuPercent[2]) &&
                    s.LogicalCpuPercent[3] == 75 && Double.IsNaN(s.LogicalCpuPercent[4]), "Sparse sensor slots must not shift CPU identities.");
            }, passed, failed);
            Check("controller_receipt_requires_exact_request_and_action", delegate
            {
                Dictionary<string, object> r = JsonValue.Bag(new JavaScriptSerializer().DeserializeObject(
                    "{\"schemaVersion\":1,\"requestId\":\"request-a\",\"action\":\"stop\",\"accepted\":true}"));
                Require(ControllerReceipt.IsFor(r, "request-a", "stop"), "Matching receipt should be accepted.");
                Require(!ControllerReceipt.IsFor(r, "request-b", "stop") && !ControllerReceipt.IsFor(r, "request-a", "play"),
                    "Another command's receipt cannot acknowledge the pending command.");
            }, passed, failed);
            Check("argv_quotes_and_trailing_backslashes_round_trip", delegate
            {
                string[] examples = { "", "plain", @"C:\work bench\controller.ps1", "C:\\folder\\", "a\"b", "\\\\host\\share\\" };
                foreach (string value in examples)
                    Require(ParseOneWindowsArgument(WorkbenchForm.QuoteArgument(value)) == value, "Windows argv did not round-trip.");
            }, passed, failed);
            Check("stale_or_owned_session_blocks_new_exclusive_work", delegate
            {
                DateTime now = DateTime.UtcNow;
                TelemetryStatus s = new TelemetryStatus { UpdatedUtc = now, GameOwned = true };
                s.AllowedActions.Add("play"); s.AllowedActions.Add("build");
                Require(!ControllerPermission.IsAllowed("play", s, now, false, false), "An owned game blocks another play.");
                s.GameOwned = false; s.UpdatedUtc = now.AddSeconds(-6);
                Require(!ControllerPermission.IsAllowed("build", s, now, false, false), "Stale ownership blocks a build.");
                s.UpdatedUtc = now;
                Require(!ControllerPermission.IsAllowed("build", s, now, true, false), "Unacknowledged work remains pending.");
            }, passed, failed);
            Check("controller_authorized_stop_cancel_survive_pending_request", delegate
            {
                DateTime now = DateTime.UtcNow;
                TelemetryStatus s = new TelemetryStatus { UpdatedUtc = now, GameOwned = true, CanStop = true, CanCancel = true };
                s.AllowedActions.Add("stop"); s.AllowedActions.Add("cancel");
                Require(ControllerPermission.IsAllowed("stop", s, now, true, false) &&
                    ControllerPermission.IsAllowed("cancel", s, now, true, false), "Controller-authorized safety actions must stay available.");
                Require(!ControllerPermission.IsAllowed("stop", s, now, true, true), "An unacknowledged duplicate stop must remain blocked.");
                s.CanStop = false;
                Require(!ControllerPermission.IsAllowed("stop", s, now, false, false), "Owned alone does not authorize stop.");
            }, passed, failed);
            Check("effective_resolution_and_upscaling_are_not_inferred", delegate
            {
                TelemetryStatus s = Parse("{\"schemaVersion\":1,\"candidateLabel\":\"Requested 4K Quality\"}");
                string summary = TelemetryCanvas.EffectiveSummary(s);
                Require(summary.Contains("resolution N/A") && summary.Contains("DLSS N/A"), "A request label must not certify effective settings.");
                bool rejected = false;
                try { Parse("{\"schemaVersion\":2}"); } catch (InvalidDataException) { rejected = true; }
                Require(rejected, "Unsupported status schema must fail closed.");
            }, passed, failed);

            Check("local_goal_credit_requires_current_runtime_subject", delegate
            {
                string commit = new string('a', 40), runtime = new string('b', 64), other = new string('c', 64);
                TelemetryStatus current = new TelemetryStatus { CandidateCommit = commit, RuntimeSha256 = runtime, NativeFps = 120, VendorShownFps = 240 };
                Dictionary<string, object> empty = LocalGoalCard.BindToSubject(new Dictionary<string, object>(), current);
                Require(LocalGoalCard.ReadScore(empty) == 0, "Loading/live FPS cannot create verified goal credit.");
                Dictionary<string, object> proof = new Dictionary<string, object> {
                    { "modelId", "workbench-local-v1" }, { "scorePercent", 10 }, { "candidateCommit", commit }, { "runtimeSha256", runtime },
                    { "updatedUtc", DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture) }, { "profileSha256", new string('d', 64) }
                };
                Require(LocalGoalCard.ReadScore(LocalGoalCard.BindToSubject(proof, current)) == 10,
                    "An identity-matched calculated snapshot should retain its actual credit.");
                current.RuntimeSha256 = other;
                Require(LocalGoalCard.ReadScore(LocalGoalCard.BindToSubject(proof, current)) == 0,
                    "Another executable's score must not transfer.");
                current.RuntimeSha256 = "";
                Require(LocalGoalCard.ReadScore(LocalGoalCard.BindToSubject(proof, current)) == 0,
                    "Missing runtime identity cannot fall back to a configured commit/hash.");
                current.RuntimeSha256 = runtime; current.ProfileSha256 = other;
                Require(LocalGoalCard.ReadScore(LocalGoalCard.BindToSubject(proof, current)) == 0,
                    "A known graphics-profile mismatch must not inherit credit.");
                current.ProfileSha256 = new string('d', 64);
                proof["milestoneCreditPercent"] = 6;
                Require(LocalGoalCard.ReadScore(LocalGoalCard.BindToSubject(proof, current)) == 0,
                    "Game credit needs a matching hardware identity, not just a profile.");
                current.HardwareId = "test-rig"; proof["hardwareId"] = "test-rig";
                current.LocalSubjectError = "configured receipt mismatch";
                Require(LocalGoalCard.ReadScore(LocalGoalCard.BindToSubject(proof, current)) == 0,
                    "An attempted subject validation failure must not be bypassed by matching status IDs.");
            }, passed, failed);

            Dictionary<string, object> report = new Dictionary<string, object> {
                { "schemaVersion", 1 }, { "kind", "workbench-contract-checks" }, { "utc", DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture) },
                { "passed", passed.Count }, { "failed", failed.Count }, { "checks", passed.ToArray() }, { "failures", failed.ToArray() },
                { "controllerInvoked", false }, { "browserInitialized", false }, { "networkInvoked", false }
            };
            try
            {
                string folder = Path.GetDirectoryName(outputPath);
                if (!String.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);
                File.WriteAllText(outputPath, new JavaScriptSerializer().Serialize(report), new UTF8Encoding(false));
            }
            catch { return 2; }
            return failed.Count == 0 ? 0 : 1;
        }
        private static TelemetryStatus Parse(string json)
        {
            return TelemetryStatus.Parse(JsonValue.Bag(new JavaScriptSerializer().DeserializeObject(json)));
        }
        private static void Check(string name, Action action, List<string> passed, List<string> failed)
        {
            try { action(); passed.Add(name); }
            catch (Exception e) { failed.Add(name + ": " + e.Message); }
        }
        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
        private static string ParseOneWindowsArgument(string encoded)
        {
            // Independent parser of the documented backslash/quote argv grammar for one quoted argument.
            StringBuilder result = new StringBuilder();
            bool quoted = false;
            for (int i = 0; i < encoded.Length; i++)
            {
                int slashes = 0;
                while (i < encoded.Length && encoded[i] == '\\') { slashes++; i++; }
                if (i == encoded.Length) { result.Append('\\', slashes); break; }
                char c = encoded[i];
                if (c == '"')
                {
                    result.Append('\\', slashes / 2);
                    if ((slashes % 2) != 0) result.Append('"');
                    else quoted = !quoted;
                }
                else
                {
                    result.Append('\\', slashes);
                    if (!quoted && Char.IsWhiteSpace(c)) throw new InvalidOperationException("Unexpected second argv token.");
                    result.Append(c);
                }
            }
            Require(!quoted, "Unclosed argv quote.");
            return result.ToString();
        }
    }
}

namespace PortWatchWorkbench
{
    internal sealed class LocalGoalCard : Control
    {
        internal Dictionary<string, object> Progress;
        internal PortWatchEntry CommunityEntry;
        internal LocalGoalCard()
        {
            Height = 164;
            DoubleBuffered = true;
            BackColor = WorkbenchTheme.Card;
            ResizeRedraw = true;
            AccessibleName = "Local evidence goal score, separate from PortWatch rating";
        }
        internal static bool HasSnapshot(Dictionary<string, object> progress)
        {
            double? score = JsonValue.Number(progress, "scorePercent");
            return JsonValue.String(progress, "modelId", "") == "workbench-local-v1" &&
                score.HasValue && score.Value >= 0 && score.Value <= 100 && JsonValue.Bool(progress, "uiSubjectVerified");
        }
        internal static Dictionary<string, object> Unavailable(string reason)
        {
            return new Dictionary<string, object> { { "validationMessage", reason } };
        }
        internal static string ReadBoundedText(string path, int maximumBytes)
        {
            using (FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (MemoryStream bytes = new MemoryStream())
            {
                byte[] buffer = new byte[8192];
                int count;
                while ((count = stream.Read(buffer, 0, Math.Min(buffer.Length, maximumBytes + 1 - (int)bytes.Length))) > 0)
                {
                    bytes.Write(buffer, 0, count);
                    if (bytes.Length > maximumBytes) throw new InvalidDataException("Local progress input exceeds its size limit.");
                }
                return Encoding.UTF8.GetString(bytes.ToArray()).TrimStart('\uFEFF');
            }
        }

        internal static void ResolveReceiptSubject(TelemetryStatus current, string stateRoot, string subjectPath, string profileProofRoot)
        {
            if (current == null) return;
            Dictionary<string, object> currentRun = null;
            try
            {
                if (Regex.IsMatch(current.RunId ?? "", "^[a-f0-9]{32}$"))
                {
                    currentRun = JsonValue.ReadFile(Path.Combine(stateRoot, "runs", current.RunId, "result.json"), 2097152);
                    Dictionary<string, object> candidate = JsonValue.Bag(JsonValue.Get(currentRun, "candidate"));
                    if (JsonValue.String(currentRun, "runId", "") != current.RunId ||
                        !String.Equals(JsonValue.String(candidate, "commit", ""), current.CandidateCommit, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("Current run receipt does not match the controller candidate.");
                    string runtime = JsonValue.String(candidate, "sha256", "");
                    if (!Regex.IsMatch(runtime, "^[a-fA-F0-9]{64}$")) throw new InvalidDataException("Run candidate hash is unavailable.");
                    if (String.IsNullOrEmpty(current.RuntimeSha256)) current.RuntimeSha256 = runtime;
                    else if (!String.Equals(current.RuntimeSha256, runtime, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("Controller and run candidate hashes differ.");
                }
                if (String.IsNullOrEmpty(subjectPath)) return;
                Dictionary<string, object> subject = JsonValue.ReadFile(subjectPath, 262144);
                string runId = JsonValue.String(subject, "runId", "");
                if (JsonValue.Number(subject, "schemaVersion") != 1 || !Regex.IsMatch(runId, "^[a-f0-9]{32}$"))
                    throw new InvalidDataException("Local subject schema or run identity is unavailable.");
                string resultPath = Path.Combine(stateRoot, "runs", runId, "result.json");
                Dictionary<string, object> run = currentRun != null && current.RunId == runId
                    ? currentRun : JsonValue.ReadFile(resultPath, 2097152);
                Dictionary<string, object> c = JsonValue.Bag(JsonValue.Get(run, "candidate"));
                if (JsonValue.String(run, "runId", "") != runId ||
                    !Same(subject, "runtimeSha256", c, "sha256") || !Same(subject, "candidateCommit", c, "commit") ||
                    !Same(subject, "nativePid", run, "nativePid") || !Same(subject, "nativeCreationFileTime", run, "nativeCreationFileTime") ||
                    !Same(subject, "runtimeSha256", current.RuntimeSha256) || !Same(subject, "candidateCommit", current.CandidateCommit))
                    throw new InvalidDataException("Local subject is not bound to this exact runtime and native lifetime.");
                bool active = current.GameOwned || current.CanCancel || !String.IsNullOrEmpty(current.ControllerPid);
                if (active)
                {
                    if (current.RunId != runId || !Same(subject, "controllerPid", current.ControllerPid) ||
                        !Same(subject, "controllerCreationFileTime", current.ControllerCreationFileTime))
                        throw new InvalidDataException("Local subject belongs to another active controller.");
                }
                else if (!ClosureVerified(run, resultPath, runId, profileProofRoot))
                    throw new InvalidDataException("Recorded subject is awaiting positive closure/preservation proof.");

                string profile = JsonValue.String(subject, "profileSha256", "");
                string hardware = JsonValue.String(subject, "hardwareId", "");
                if (!Regex.IsMatch(profile, "^[a-fA-F0-9]{64}$") || String.IsNullOrWhiteSpace(hardware))
                    throw new InvalidDataException("Local subject has no exact profile/hardware identity.");
                if ((!String.IsNullOrEmpty(current.ProfileSha256) && !String.Equals(current.ProfileSha256, profile, StringComparison.OrdinalIgnoreCase)) ||
                    (!String.IsNullOrEmpty(current.HardwareId) && !String.Equals(current.HardwareId, hardware, StringComparison.Ordinal)))
                    throw new InvalidDataException("Controller and recorded profile/hardware identities differ.");
                current.ProfileSha256 = profile;
                current.HardwareId = hardware;
                current.ProfileVerifiedForWindow = JsonValue.Bool(subject, "profileVerifiedForWindow");
                current.LocalSubjectError = "";
            }
            catch (Exception e) { current.LocalSubjectError = WorkbenchTheme.Clean(e.Message, 230); }
        }

        private static bool Same(Dictionary<string, object> left, string leftKey, Dictionary<string, object> right, string rightKey)
        {
            return Same(left, leftKey, JsonValue.String(right, rightKey, ""));
        }
        private static bool Same(Dictionary<string, object> left, string key, string value)
        {
            string actual = JsonValue.String(left, key, "");
            return !String.IsNullOrWhiteSpace(actual) && !String.IsNullOrWhiteSpace(value) &&
                String.Equals(actual, value, StringComparison.OrdinalIgnoreCase);
        }
        private static bool Preserved(Dictionary<string, object> value)
        {
            return JsonValue.Bool(value, "closureComplete") && JsonValue.Bool(value, "normalRuntimeUnchanged") &&
                JsonValue.Bool(value, "normalProfileUnchanged") && JsonValue.Bool(value, "sourceUnchanged");
        }
        private static bool ClosureVerified(Dictionary<string, object> run, string resultPath, string runId, string profileProofRoot)
        {
            if (JsonValue.String(run, "runId", "") != runId || !JsonValue.Date(run, "finishedUtc").HasValue ||
                !JsonValue.Bool(run, "closureComplete")) return false;
            if (Preserved(run)) return true;
            string repairPath = Path.Combine(Path.GetDirectoryName(resultPath), "closure-reconciliation.json");
            Dictionary<string, object> repair = JsonValue.ReadFile(repairPath, 1048576);
            if (JsonValue.Number(repair, "schemaVersion") != 1 || JsonValue.String(repair, "kind", "") != "profile-closure-reconciliation" ||
                JsonValue.String(repair, "runId", "") != runId || !JsonValue.Date(repair, "finishedUtc").HasValue ||
                !JsonValue.Bool(repair, "complete") || !Preserved(repair) ||
                !HashMatches(resultPath, JsonValue.String(repair, "originalResultSha256", ""))) return false;
            Dictionary<string, object> c = JsonValue.Bag(JsonValue.Get(run, "candidate"));
            if (!Same(repair, "runtimeSha256", c, "sha256") || !Same(repair, "candidateCommit", c, "commit") ||
                !Same(repair, "nativePid", run, "nativePid") || !Same(repair, "nativeCreationFileTime", run, "nativeCreationFileTime")) return false;
            if (String.IsNullOrEmpty(profileProofRoot) || !Path.IsPathRooted(profileProofRoot)) return false;
            string expectedProfile = Path.Combine(profileProofRoot, "wb-" + runId + "-settings.json");
            if (!Same(repair, "profileProofPath", expectedProfile) || !Same(run, "profileProof", expectedProfile) ||
                !HashMatches(expectedProfile, JsonValue.String(repair, "profileProofSha256", ""))) return false;
            Dictionary<string, object> profile = JsonValue.ReadFile(expectedProfile, 1048576);
            if (!JsonValue.Bool(profile, "Closed") || !JsonValue.Bool(profile, "NormalProfileUnchanged") ||
                !String.IsNullOrEmpty(JsonValue.String(profile, "Error", ""))) return false;
            Dictionary<string, object> before = JsonValue.Bag(JsonValue.Get(run, "sourceBefore"));
            Dictionary<string, object> after = JsonValue.Bag(JsonValue.Get(repair, "sourceAfter"));
            return Same(before, "head", after, "head") && Same(before, "fingerprint", after, "fingerprint") &&
                JsonValue.Get(repair, "performanceQualified") is bool && !JsonValue.Bool(repair, "performanceQualified");
        }
        private static bool HashMatches(string path, string expected)
        {
            if (!Regex.IsMatch(expected ?? "", "^[a-fA-F0-9]{64}$")) return false;
            using (FileStream file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (SHA256 sha = SHA256.Create())
            {
                if (file.Length > 2097152) return false;
                string actual = BitConverter.ToString(sha.ComputeHash(file)).Replace("-", "");
                return String.Equals(actual, expected, StringComparison.OrdinalIgnoreCase);
            }
        }

        internal static Dictionary<string, object> BindToSubject(Dictionary<string, object> progress, TelemetryStatus current)
        {
            if (progress == null || progress.Count == 0) return Unavailable("No verified local snapshot is loaded.");
            string prior = JsonValue.String(progress, "validationMessage", "");
            if (!String.IsNullOrEmpty(prior)) return Unavailable(prior);
            string commit = JsonValue.String(progress, "candidateCommit", "");
            string runtime = JsonValue.String(progress, "runtimeSha256", "");
            string expectedRuntime = current == null ? "" : current.RuntimeSha256;
            if (current == null || !Regex.IsMatch(commit, "^[a-fA-F0-9]{40}$") ||
                !String.Equals(commit, current.CandidateCommit, StringComparison.OrdinalIgnoreCase) ||
                !Regex.IsMatch(runtime, "^[a-fA-F0-9]{64}$") ||
                !String.Equals(runtime, expectedRuntime, StringComparison.OrdinalIgnoreCase))
                return Unavailable("Snapshot runtime/commit does not match the controller's candidate.");
            double gameCredit = JsonValue.NonNegative(progress, "milestoneCreditPercent") ?? 0;
            double nativeCredit = JsonValue.NonNegative(progress, "nativeCreditPercent") ?? 0;
            if ((gameCredit > 0 || nativeCredit > 0) && !String.IsNullOrEmpty(current.LocalSubjectError))
                return Unavailable("Configured subject validation failed: " + current.LocalSubjectError);
            if ((gameCredit > 0 || nativeCredit > 0) && (String.IsNullOrEmpty(current.ProfileSha256) || String.IsNullOrEmpty(current.HardwareId)))
                return Unavailable("Game/native credit is awaiting an exact profile and hardware subject. " + current.LocalSubjectError);
            if (nativeCredit > 0 && current.ProfileVerifiedForWindow.HasValue && !current.ProfileVerifiedForWindow.Value)
                return Unavailable("This subject has no verified effective profile for native-performance credit.");
            if (!String.IsNullOrEmpty(current.ProfileSha256) &&
                !String.Equals(current.ProfileSha256, JsonValue.String(progress, "profileSha256", ""), StringComparison.OrdinalIgnoreCase))
                return Unavailable("Snapshot graphics-profile identity does not match this controller.");
            if (!String.IsNullOrEmpty(current.HardwareId) &&
                !String.Equals(current.HardwareId, JsonValue.String(progress, "hardwareId", ""), StringComparison.Ordinal))
                return Unavailable("Snapshot hardware identity does not match this controller.");
            double? score = JsonValue.Number(progress, "scorePercent");
            if (JsonValue.String(progress, "modelId", "") != "workbench-local-v1" ||
                !score.HasValue || score.Value < 0 || score.Value > 100 || !JsonValue.Date(progress, "updatedUtc").HasValue)
                return Unavailable("Calculated snapshot model, score or evidence time is unavailable.");
            progress["uiSubjectVerified"] = true;
            return progress;
        }
        internal static double ReadScore(Dictionary<string, object> progress)
        {
            return HasSnapshot(progress) ? JsonValue.Number(progress, "scorePercent").Value : 0;
        }
        internal static string Describe(Dictionary<string, object> progress)
        {
            if (!HasSnapshot(progress))
                return "0 verified credit loaded. " + JsonValue.String(progress, "validationMessage", "Awaiting verified local evidence.") + "\nThis is not a measured 0 FPS or an official PortWatch rating.";
            StringBuilder text = new StringBuilder();
            text.AppendLine("LOCAL GOAL SCORE / workbench-local-v1");
            text.AppendLine("Evidence-based lower bound for this rig and candidate; not a PortWatch rating.");
            text.AppendLine(WorkbenchTheme.Clean(JsonValue.String(progress, "EvidenceSummary", ""), 450));
            text.AppendLine("Evidence checked " + JsonValue.String(progress, "updatedUtc", "not reported"));
            text.AppendLine("Qualified window ended " + JsonValue.String(progress, "performanceWindowEndUtc", "not measured"));
            text.AppendLine("Candidate " + WorkbenchTheme.Clean(JsonValue.String(progress, "candidateLabel", ""), 100));
            text.AppendLine("Commit " + WorkbenchTheme.ShortCommit(JsonValue.String(progress, "candidateCommit", "")));
            text.AppendLine("Runtime SHA " + WorkbenchTheme.ShortCommit(JsonValue.String(progress, "runtimeSha256", "")));
            text.AppendLine("Profile SHA " + WorkbenchTheme.ShortCommit(JsonValue.String(progress, "profileSha256", "")));
            text.AppendLine("Hardware " + WorkbenchTheme.Clean(JsonValue.String(progress, "hardwareId", ""), 120));
            text.AppendLine("Repository " + WorkbenchTheme.Clean(JsonValue.String(progress, "repository", ""), 120));
            foreach (string group in new[] { "readiness", "milestones" })
            {
                text.AppendLine();
                text.AppendLine(group.ToUpperInvariant());
                foreach (object item in JsonValue.Array(progress, group).Take(8))
                {
                    Dictionary<string, object> row = JsonValue.Bag(item);
                    text.AppendLine(WorkbenchTheme.Clean(JsonValue.String(row, "label", ""), 90) + ": " +
                        WorkbenchTheme.Clean(JsonValue.String(row, "state", "unknown"), 35) + " — " +
                        WorkbenchTheme.Clean(JsonValue.String(row, "reason", ""), 140) +
                        (String.IsNullOrEmpty(JsonValue.String(row, "observedUtc", "")) ? "" : " [observed " + JsonValue.String(row, "observedUtc", "") + "]"));
                }
            }
            object[] missing = JsonValue.Array(progress, "missingEvidence");
            if (missing.Length > 0)
            {
                text.AppendLine();
                text.AppendLine("MISSING EVIDENCE");
                foreach (object item in missing.Take(6)) text.AppendLine(WorkbenchTheme.Clean(Convert.ToString(item), 160));
            }
            return text.ToString();
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            using (SolidBrush b = new SolidBrush(WorkbenchTheme.Card)) g.FillRectangle(b, ClientRectangle);
            using (Pen p = new Pen(WorkbenchTheme.Border)) g.DrawRectangle(p, 0, 0, Width - 1, Height - 1);
            using (SolidBrush b = new SolidBrush(WorkbenchTheme.Pink)) g.FillRectangle(b, 0, 0, 3, Height);
            bool valid = HasSnapshot(Progress);
            double score = ReadScore(Progress);
            bool approximate = valid && JsonValue.Bool(Progress, "scoreIsApproximate");
            WorkbenchTheme.DrawText(g, "LOCAL GOAL SCORE · 1 RIG", WorkbenchTheme.Tiny, WorkbenchTheme.Pink, 15, 8, Width - 30, 18);
            WorkbenchTheme.DrawText(g, valid ? "Verified local credit" : "Awaiting verified evidence", WorkbenchTheme.Bold,
                WorkbenchTheme.Text, 15, 32, Width - 145, 25);
            WorkbenchTheme.DrawText(g, (approximate ? "~" : "") + score.ToString("0.0", CultureInfo.InvariantCulture) + "%",
                WorkbenchTheme.Number, WorkbenchTheme.Text, new RectangleF(Math.Max(15, Width - 142), 28, 125, 38), StringAlignment.Far);
            string breakdown = valid
                ? "Ready " + Credit(Progress, "readinessCreditPercent") + "/10  ·  Game " + Credit(Progress, "milestoneCreditPercent") +
                    "/30  ·  Native " + Credit(Progress, "nativeCreditPercent") + "/60"
                : "0 verified credit loaded · no FPS inference";
            WorkbenchTheme.DrawText(g, breakdown, WorkbenchTheme.Tiny, WorkbenchTheme.Cyan, 15, 66, Width - 30, 18);
            DateTime? updated = JsonValue.Date(Progress, "updatedUtc");
            string coverage = valid ? "Evidence coverage " + WorkbenchTheme.Metric(JsonValue.Number(Progress, "evidenceCoveragePercent"), "%", "0") +
                " · checked " + (updated.HasValue ? updated.Value.ToString("HH:mm 'UTC'", CultureInfo.InvariantCulture) : "time N/A") : "Loading / live cap counters earn no gameplay credit";
            WorkbenchTheme.DrawText(g, coverage, WorkbenchTheme.Tiny, WorkbenchTheme.Muted, 15, 87, Width - 30, 18);
            double? native = valid ? JsonValue.NonNegative(Progress, "nativeGameplayFps") : null;
            string performance = native.HasValue ? "Qualified native gameplay  " + native.Value.ToString("0.0", CultureInfo.InvariantCulture) + " FPS" : "Qualified native gameplay FPS: not measured";
            WorkbenchTheme.DrawText(g, performance, WorkbenchTheme.Tiny, WorkbenchTheme.Text, 15, 108, Width - 30, 18);
            string published = "PortWatch: published rating pending";
            if (CommunityEntry != null && CommunityEntry.IsRated && CommunityEntry.ScorePercent.HasValue)
                published = "PortWatch: " + CommunityEntry.ScorePercent.Value.ToString("0.0", CultureInfo.InvariantCulture) + "% official published rating";
            else if (CommunityEntry != null && CommunityEntry.PublishedScorePercent.HasValue)
                published = "PortWatch: " + CommunityEntry.PublishedScorePercent.Value.ToString("0.0", CultureInfo.InvariantCulture) + "% published / unranked";
            WorkbenchTheme.DrawText(g, published, WorkbenchTheme.Tiny, WorkbenchTheme.Muted, 15, 129, Width - 30, 18);
            WorkbenchTheme.DrawText(g, "Local model · not a PortWatch rating · hover for evidence", WorkbenchTheme.Tiny,
                WorkbenchTheme.Orange, 15, 149, Width - 30, 16);
        }
        private static string Credit(Dictionary<string, object> progress, string name)
        {
            return WorkbenchTheme.NumberText(JsonValue.NonNegative(progress, name), "0.#");
        }
    }
}
