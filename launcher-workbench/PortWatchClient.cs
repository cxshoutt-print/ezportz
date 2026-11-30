// PortWatch public data + validated local nomination outbox.
// C# 5 / .NET Framework 4.x. Reference System.Web.Extensions.dll.
// Reviewed source: 4lwayz/portwatch-vi @ c57a2a2b927d2392d875572e62a49851ca826058.
// No authentication, cookie reads, Origin overrides, benchmark uploads or HTTP POSTs live here.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

namespace PortWatchWorkbench
{
    public sealed class PortWatchEntry
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Repository { get; set; }
        public string RepositoryUrl { get; set; }
        public string Status { get; set; }
        public string RegistryStatus { get; set; }
        public string PublishedStatus { get; set; }
        public double? ScorePercent { get; set; }
        public string RayTracingMode { get; set; }
        public int Testers { get; set; }
        public int Reports { get; set; }
        public double? PublishedScorePercent { get; set; }
        public string PublishedRayTracingMode { get; set; }
        public int PublishedTesters { get; set; }
        public int PublishedReports { get; set; }
        public int RegisteredTesters { get; set; }
        public bool IsRegistryVerified { get; set; }
        public bool IsRated { get { return ScorePercent.HasValue; } }
        public bool IsLeaderEligible { get; set; }
        internal PortWatchEntry Copy() { return (PortWatchEntry)MemberwiseClone(); }
    }

    public sealed class PortWatchToolkitEntry
    {
        public string Name { get; set; }
        public string Repository { get; set; }
        public string RepositoryUrl { get; set; }
        public string Kind { get; set; }
        public string Description { get; set; }
        public int? Stars { get; set; }
        public int? Forks { get; set; }
        public DateTime? LastPushUtc { get; set; }
        internal PortWatchToolkitEntry Copy() { return (PortWatchToolkitEntry)MemberwiseClone(); }
    }

    public sealed class PortWatchSnapshot
    {
        public PortWatchEntry Local { get; set; }
        public PortWatchEntry Upstream { get; set; }
        public PortWatchEntry Leader { get; set; }
        public PortWatchEntry[] Entries { get; set; }
        public DateTime CheckedUtc { get; set; }
        public DateTime? LastSuccessfulFetchUtc { get; set; }
        public DateTime? RegistryLastSuccessfulFetchUtc { get; set; }
        public DateTime? PublishedUtc { get; set; }
        public DateTime? NextRefreshUtc { get; set; }
        public bool IsStale { get; set; }
        public string StatusMessage { get; set; }
        public string ScoreSourceUrl { get; set; }
        public string RegistrySourceUrl { get; set; }
        public string ScoreETag { get; set; }
        public string ReferenceDescription { get; set; }
        public PortWatchToolkitEntry[] Toolkits { get; set; }
        public DateTime? ToolkitPublishedUtc { get; set; }
        public DateTime? ToolkitLastSuccessfulFetchUtc { get; set; }
        public bool ToolkitIsStale { get; set; }
        public string ToolkitStatusMessage { get; set; }
        public string ToolkitSourceUrl { get; set; }
    }

    public sealed class PortWatchNominationDraft
    {
        public string Repository { get; private set; }
        public string RepositoryUrl { get { return "https://github.com/" + Repository; } }
        public string ExecutableName { get; private set; }
        public string Reason { get; private set; }
        public string PayloadJson { get; private set; }
        public string PayloadSha256 { get; private set; }
        public DateTime CreatedUtc { get; private set; }
        public DateTime? PublicRepositoryVerifiedUtc { get; private set; }
        public bool IsPublicRepositoryVerified { get { return PublicRepositoryVerifiedUtc.HasValue; } }
        internal PortWatchNominationDraft(string repo, string exe, string reason, string payload,
                                         DateTime created, DateTime? verified)
        {
            Repository = repo; ExecutableName = exe; Reason = reason; PayloadJson = payload;
            PayloadSha256 = PortWatchClient.HashText(payload);
            CreatedUtc = created; PublicRepositoryVerifiedUtc = verified;
        }
    }

    public sealed class PortWatchClient : IDisposable
    {
        public const string ScoreUrl = "https://portwatch-vi.xyz/data/community.json";
        public const string RegistryUrl = "https://portwatch-vi.xyz/api/lab/builds";
        public const string ToolkitUrl = "https://portwatch-vi.xyz/data/tracker.json";
        public const string NominationPageUrl = "https://portwatch-vi.xyz/lab/#nominate";
        public const string ReviewedSourceUrl =
            "https://github.com/4lwayz/portwatch-vi/tree/c57a2a2b927d2392d875572e62a49851ca826058";
        public const int MinimumModeTesters = 25;
        private const int MaximumJsonBytes = 2 * 1024 * 1024;
        private static readonly Regex RepoPattern = new Regex(
            @"^[A-Za-z0-9_.-]{1,39}/[A-Za-z0-9_.-]{1,100}$", RegexOptions.CultureInvariant);
        private static readonly Regex ExePattern = new Regex(
            @"^[A-Za-z0-9][A-Za-z0-9_. -]{0,55}\.exe$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private readonly object gate = new object();
        private readonly CancellationTokenSource lifetime = new CancellationTokenSource();
        private readonly Endpoint scores = new Endpoint(ScoreUrl, 60);
        private readonly Endpoint registry = new Endpoint(RegistryUrl, 60);
        private readonly Endpoint toolkit = new Endpoint(ToolkitUrl, 300);
        private int disposed;
        public string LocalRepository { get; private set; }
        public string UpstreamRepository { get; private set; }

        private sealed class Endpoint
        {
            internal readonly string Url;
            internal readonly int MinimumSeconds;
            internal object Data;
            internal string ETag, Error;
            internal DateTime? ModifiedUtc, SuccessUtc;
            internal DateTime NextUtc = DateTime.MinValue;
            internal int Failures;
            internal Endpoint(string url, int seconds) { Url = url; MinimumSeconds = seconds; }
        }
        private sealed class Feed
        {
            internal DateTime PublishedUtc;
            internal string Reference;
            internal readonly List<PortWatchEntry> Entries = new List<PortWatchEntry>();
        }
        private sealed class ToolkitFeed
        {
            internal DateTime PublishedUtc;
            internal readonly List<PortWatchToolkitEntry> Entries = new List<PortWatchToolkitEntry>();
        }
        private sealed class RegistryEntry
        {
            internal string Id, Name, Repository, Status;
            internal int Testers;
        }
        private sealed class RawReply
        {
            internal bool NotModified;
            internal string Text, ETag;
            internal DateTime? ModifiedUtc;
            internal int CacheSeconds;
        }
        private sealed class RemoteFailure : IOException
        {
            internal int RetrySeconds;
            internal RemoteFailure(string message, int retrySeconds) : base(message) { RetrySeconds = retrySeconds; }
        }

        public PortWatchClient(string localRepository, string upstreamRepository)
        {
            LocalRepository = String.IsNullOrWhiteSpace(localRepository) ? "" : RequireRepository(localRepository);
            UpstreamRepository = RequireRepository(upstreamRepository);
        }

        // Call off the UI thread. Concurrent callers serialize; cancellation aborts the active request.
        // Manual refresh honors the same cadence/backoff and cannot force rapid requests.
        public PortWatchSnapshot Fetch(CancellationToken cancellationToken)
        {
            if (Interlocked.CompareExchange(ref disposed, 0, 0) != 0) throw new ObjectDisposedException("PortWatchClient");
            using (CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, lifetime.Token))
            {
                lock (gate)
                {
                    linked.Token.ThrowIfCancellationRequested();
                    Refresh(scores, ParseCommunity, linked.Token);
                    Refresh(registry, ParseRegistry, linked.Token);
                    Refresh(toolkit, ParseToolkit, linked.Token);
                    return Snapshot(DateTime.UtcNow);
                }
            }
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref disposed, 1) == 0) lifetime.Cancel();
            // Do not dispose the CTS while a concurrent Fetch is still linking/registering callbacks.
            // Its managed state is collected with this client; no polling thread is owned by the client.
        }

        private static JavaScriptSerializer Json()
        {
            return new JavaScriptSerializer { MaxJsonLength = MaximumJsonBytes, RecursionLimit = 64 };
        }

        private static void Refresh(Endpoint endpoint, Func<string, object> parse, CancellationToken token)
        {
            DateTime now = DateTime.UtcNow;
            if (now < endpoint.NextUtc) return;
            try
            {
                RawReply reply = ReadPublic(endpoint.Url, endpoint.ETag, endpoint.ModifiedUtc, token);
                object parsed = reply.NotModified ? endpoint.Data : parse(reply.Text);
                if (parsed == null) throw new InvalidDataException("304 received without a validated cached document.");
                endpoint.Data = parsed;
                if (!reply.NotModified)
                {
                    endpoint.ETag = reply.ETag;
                    endpoint.ModifiedUtc = reply.ModifiedUtc;
                }
                endpoint.SuccessUtc = DateTime.UtcNow;
                endpoint.Error = null; endpoint.Failures = 0;
                endpoint.NextUtc = endpoint.SuccessUtc.Value.AddSeconds(Math.Max(endpoint.MinimumSeconds, reply.CacheSeconds));
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                token.ThrowIfCancellationRequested();
                if (!(ex is WebException || ex is IOException || ex is ArgumentException ||
                      ex is FormatException || ex is InvalidOperationException || ex is NotSupportedException)) throw;
                endpoint.Failures = Math.Min(8, endpoint.Failures + 1);
                int delay = Math.Min(900, 60 * (1 << (endpoint.Failures - 1)));
                RemoteFailure remote = ex as RemoteFailure;
                if (remote != null) delay = Math.Max(delay, remote.RetrySeconds);
                endpoint.Error = CleanText(ex.Message, 240);
                endpoint.NextUtc = DateTime.UtcNow.AddSeconds(Math.Max(endpoint.MinimumSeconds, delay));
                // Retain only the previous validated document; an invalid response cannot become last-good.
            }
        }

        private static RawReply ReadPublic(string url, string etag, DateTime? modified, CancellationToken token)
        {
            Uri uri = new Uri(url, UriKind.Absolute);
            bool portWatch = uri.Scheme == "https" && uri.Host == "portwatch-vi.xyz" &&
                (uri.AbsolutePath == "/data/community.json" || uri.AbsolutePath == "/api/lab/builds" ||
                 uri.AbsolutePath == "/data/tracker.json");
            bool publicRepo = uri.Scheme == "https" && uri.Host == "api.github.com" &&
                uri.AbsolutePath.StartsWith("/repos/", StringComparison.Ordinal) &&
                RepoPattern.IsMatch(uri.AbsolutePath.Substring(7));
            if ((!portWatch && !publicRepo) || !String.IsNullOrEmpty(uri.Query) || !String.IsNullOrEmpty(uri.UserInfo))
                throw new InvalidOperationException("Only fixed public PortWatch data and GitHub repository metadata are permitted.");
            token.ThrowIfCancellationRequested();
            // Numeric TLS1.2 keeps compilation compatible with the .NET4 reference surface.
            ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;
            HttpWebRequest request = (HttpWebRequest)WebRequest.Create(uri);
            request.Method = "GET"; request.AllowAutoRedirect = false; request.UseDefaultCredentials = false;
            request.Accept = "application/json";
            request.UserAgent = "FoxhoundWorkbench/1.0 (PortWatch public data)";
            request.Timeout = 15000; request.ReadWriteTimeout = 15000;
            request.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            if (!String.IsNullOrEmpty(etag) && etag.Length <= 512 && etag.IndexOfAny(new char[] { '\r', '\n' }) < 0)
                request.Headers[HttpRequestHeader.IfNoneMatch] = etag;
            if (modified.HasValue) request.IfModifiedSince = modified.Value;
            using (token.Register(delegate { request.Abort(); }))
            {
                HttpWebResponse response = null;
                try { response = (HttpWebResponse)request.GetResponse(); }
                catch (WebException ex)
                {
                    token.ThrowIfCancellationRequested();
                    response = ex.Response as HttpWebResponse;
                    if (response == null) throw;
                }
                using (response)
                {
                    token.ThrowIfCancellationRequested();
                    if (response.StatusCode == HttpStatusCode.NotModified)
                        return new RawReply { NotModified = true, CacheSeconds = CacheSeconds(response.Headers) };
                    if (response.StatusCode != HttpStatusCode.OK)
                        throw new RemoteFailure("Public data request returned HTTP " + ((int)response.StatusCode).ToString(CultureInfo.InvariantCulture) + ".",
                            RetrySeconds(response.Headers["Retry-After"]));
                    if (response.ContentType == null || response.ContentType.IndexOf("application/json", StringComparison.OrdinalIgnoreCase) < 0)
                        throw new InvalidDataException("Public endpoint did not return JSON.");
                    if (response.ContentLength > MaximumJsonBytes) throw new InvalidDataException("Public JSON exceeds the size limit.");
                    byte[] buffer = new byte[8192];
                    using (Stream stream = response.GetResponseStream())
                    using (MemoryStream bytes = new MemoryStream())
                    {
                        int count;
                        while ((count = stream.Read(buffer, 0, buffer.Length)) != 0)
                        {
                            token.ThrowIfCancellationRequested();
                            if (bytes.Length + count > MaximumJsonBytes) throw new InvalidDataException("Public JSON exceeds the size limit.");
                            bytes.Write(buffer, 0, count);
                        }
                        return new RawReply {
                            Text = new UTF8Encoding(false, true).GetString(bytes.ToArray()),
                            ETag = response.Headers["ETag"],
                            ModifiedUtc = OptionalUtc(response.Headers["Last-Modified"]),
                            CacheSeconds = CacheSeconds(response.Headers)
                        };
                    }
                }
            }
        }

        private static int CacheSeconds(WebHeaderCollection headers)
        {
            Match match = Regex.Match(headers["Cache-Control"] ?? "", @"(?:^|,)\s*max-age\s*=\s*(\d+)", RegexOptions.IgnoreCase);
            int seconds, age;
            if (!match.Success || !Int32.TryParse(match.Groups[1].Value, out seconds)) return 0;
            Int32.TryParse(headers["Age"], out age);
            return Math.Min(86400, Math.Max(0, seconds - Math.Max(0, age)));
        }
        private static int RetrySeconds(string value)
        {
            int seconds;
            if (Int32.TryParse(value, out seconds)) return Math.Min(86400, Math.Max(0, seconds));
            DateTime? at = OptionalUtc(value);
            return at.HasValue ? (int)Math.Min(86400, Math.Max(0, (at.Value - DateTime.UtcNow).TotalSeconds)) : 0;
        }
        private static Dictionary<string, object> Obj(object value, string context)
        {
            Dictionary<string, object> result = value as Dictionary<string, object>;
            if (result == null) throw new InvalidDataException(context + " must be an object.");
            return result;
        }
        private static object Get(Dictionary<string, object> value, string key)
        {
            object found; return value.TryGetValue(key, out found) ? found : null;
        }
        private static string Str(object value) { return value as string; }
        private static int Count(object value, string context)
        {
            if (value == null) return 0;
            double? n = Number(value, context);
            if (!n.HasValue || n.Value < 0 || n.Value > Int32.MaxValue || n.Value != Math.Floor(n.Value))
                throw new InvalidDataException(context + " must be a nonnegative integer.");
            return (int)n.Value;
        }
        private static double? Number(object value, string context)
        {
            if (value == null) return null;
            if (!(value is int || value is long || value is decimal || value is double || value is float))
                throw new InvalidDataException(context + " must be numeric.");
            double n = Convert.ToDouble(value, CultureInfo.InvariantCulture);
            if (Double.IsNaN(n) || Double.IsInfinity(n)) throw new InvalidDataException(context + " must be finite.");
            return n;
        }
        private static double? Score(object value)
        {
            double? n = Number(value, "Lab score");
            if (n.HasValue && (n.Value < 0 || n.Value > 100)) throw new InvalidDataException("Lab score is outside 0..100.");
            return n;
        }
        private static DateTime? OptionalUtc(object value)
        {
            string text = Str(value); DateTimeOffset at;
            if (String.IsNullOrEmpty(text)) return null;
            return DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out at) ? (DateTime?)at.UtcDateTime : null;
        }
        private static DateTime RequiredUtc(object value, string context)
        {
            DateTime? at = OptionalUtc(value);
            if (!at.HasValue) throw new InvalidDataException(context + " is missing or invalid.");
            return at.Value;
        }
        private static string CleanText(string value, int maximum)
        {
            if (value == null) return "";
            StringBuilder text = new StringBuilder();
            foreach (char c in value) { if (!Char.IsControl(c)) text.Append(c); if (text.Length >= maximum) break; }
            return text.ToString();
        }
        private static string ReadRepository(object value)
        {
            string text = Str(value);
            return text != null && RepoPattern.IsMatch(text) ? text : "";
        }
        private static string RequireRepository(string value)
        {
            string text = (value ?? "").Trim();
            if (!RepoPattern.IsMatch(text) || text.IndexOf("..", StringComparison.Ordinal) >= 0)
                throw new ArgumentException("Repository must be a GitHub owner/name, without a URL, path or credentials.");
            return text;
        }
        private static double? LabScore(Dictionary<string, object> entry)
        {
            object lab = Get(entry, "lab");
            return lab == null ? null : Score(Get(Obj(lab, "lab"), "score"));
        }

        private static object ParseCommunity(string json)
        {
            Dictionary<string, object> root = Obj(Json().DeserializeObject(json), "Community");
            Feed feed = new Feed { PublishedUtc = RequiredUtc(Get(root, "updated"), "Community updated"),
                Reference = CleanText(Str(Get(root, "reference")), 240) };
            Dictionary<string, object> builds = Obj(Get(root, "builds"), "Community builds");
            if (builds.Count > 1000) throw new InvalidDataException("Too many community entries.");
            foreach (KeyValuePair<string, object> pair in builds)
            {
                Dictionary<string, object> b = Obj(pair.Value, "Community build");
                string repo = ReadRepository(Get(b, "repo"));
                string mode = Str(Get(b, "rt")) ?? "";
                string status = Str(Get(b, "status")) ?? "testing";
                Dictionary<string, object> modes = Get(b, "modes") == null ? new Dictionary<string, object>() : Obj(Get(b, "modes"), "modes");
                PortWatchEntry entry = new PortWatchEntry {
                    Id = CleanText(pair.Key, 160), Name = CleanText(Str(Get(b, "name")) ?? pair.Key, 160),
                    Repository = repo, RepositoryUrl = repo == "" ? "" : "https://github.com/" + repo,
                    PublishedStatus = CleanText(status, 40), Status = CleanText(status, 40),
                    PublishedScorePercent = LabScore(b), PublishedRayTracingMode = mode,
                    PublishedTesters = Count(Get(b, "testers"), "published testers"),
                    PublishedReports = Count(Get(b, "reports"), "published reports")
                };
                object publishedMode = Get(modes, mode);
                if (publishedMode != null)
                {
                    Dictionary<string, object> p = Obj(publishedMode, "published mode");
                    if (Get(p, "testers") != null) entry.PublishedTesters = Count(Get(p, "testers"), "mode testers");
                    if (Get(p, "reports") != null) entry.PublishedReports = Count(Get(p, "reports"), "mode reports");
                }
                // Exact homepage modeView / labViews rule. Never use live registry tester counts here.
                foreach (string rt in new string[] { "on", "off" })
                {
                    object rawMode = Get(modes, rt);
                    Dictionary<string, object> m = rawMode == null ? null : Obj(rawMode, "mode");
                    double? score; int testers; int reports;
                    if (mode == rt)
                    {
                        score = entry.PublishedScorePercent;
                        testers = m != null && Get(m, "testers") != null ? Count(Get(m, "testers"), "mode testers") : Count(Get(b, "testers"), "testers");
                        reports = entry.PublishedReports;
                    }
                    else
                    {
                        if (m == null || Count(Get(m, "testers"), "mode testers") <= 0) continue;
                        score = Get(m, "lab") == null ? Score(Get(m, "score")) : LabScore(m);
                        testers = Count(Get(m, "testers"), "mode testers");
                        reports = Count(Get(m, "reports"), "mode reports");
                    }
                    if (status != "testing" || !score.HasValue || testers < MinimumModeTesters) continue;
                    if (!entry.ScorePercent.HasValue || score.Value > entry.ScorePercent.Value ||
                        (score.Value == entry.ScorePercent.Value && testers > entry.Testers))
                    {
                        entry.ScorePercent = score; entry.RayTracingMode = rt;
                        entry.Testers = testers; entry.Reports = reports; entry.IsLeaderEligible = true;
                    }
                }
                feed.Entries.Add(entry);
            }
            return feed;
        }

        private static object ParseRegistry(string json)
        {
            Dictionary<string, object> root = Obj(Json().DeserializeObject(json), "Registry");
            object[] rows = Get(root, "builds") as object[];
            if (rows == null || rows.Length > 1000) throw new InvalidDataException("Registry builds must be a bounded array.");
            List<RegistryEntry> entries = new List<RegistryEntry>();
            foreach (object row in rows)
            {
                Dictionary<string, object> b = Obj(row, "Registry build");
                entries.Add(new RegistryEntry {
                    Id = CleanText(Str(Get(b, "id")), 160), Name = CleanText(Str(Get(b, "name")), 160),
                    Repository = ReadRepository(Get(b, "repo")), Status = CleanText(Str(Get(b, "status")), 40),
                    Testers = Count(Get(b, "testers"), "registry testers")
                });
            }
            return entries;
        }

        private static object ParseToolkit(string json)
        {
            Dictionary<string, object> root = Obj(Json().DeserializeObject(json), "Tracker");
            object[] tools = Get(root, "tools") as object[];
            if (tools == null || tools.Length > 1000) throw new InvalidDataException("Tracker tools must be a bounded array.");
            ToolkitFeed feed = new ToolkitFeed { PublishedUtc = RequiredUtc(Get(root, "updated"), "Tracker updated") };
            foreach (object row in tools)
            {
                Dictionary<string, object> t = Obj(row, "Toolkit entry");
                string repo = ReadRepository(Get(t, "repo"));
                if (repo.Length == 0) continue; // Never create an arbitrary executable or external URL from this feed.
                Dictionary<string, object> stats = Get(t, "stats") == null ? null : Obj(Get(t, "stats"), "Toolkit stats");
                feed.Entries.Add(new PortWatchToolkitEntry {
                    Name = CleanText(Str(Get(t, "name")) ?? repo, 160), Repository = repo,
                    RepositoryUrl = "https://github.com/" + repo,
                    Kind = CleanText(Str(Get(t, "kind")), 100), Description = CleanText(Str(Get(t, "desc")), 800),
                    Stars = stats == null || Get(stats, "stars") == null ? (int?)null : Count(Get(stats, "stars"), "stars"),
                    Forks = stats == null || Get(stats, "forks") == null ? (int?)null : Count(Get(stats, "forks"), "forks"),
                    LastPushUtc = stats == null ? null : OptionalUtc(Get(stats, "pushedAt"))
                });
            }
            return feed;
        }

        private PortWatchSnapshot Snapshot(DateTime now)
        {
            Feed feed = scores.Data as Feed;
            List<RegistryEntry> live = registry.Data as List<RegistryEntry>;
            ToolkitFeed tools = toolkit.Data as ToolkitFeed;
            List<PortWatchEntry> entries = new List<PortWatchEntry>();
            PortWatchEntry leader = null;
            if (feed != null) foreach (PortWatchEntry raw in feed.Entries)
            {
                PortWatchEntry entry = raw.Copy();
                RegistryEntry current = FindRegistry(live, entry.Repository);
                ApplyRegistry(entry, current);
                entries.Add(entry);
                if (entry.IsLeaderEligible && (leader == null || entry.ScorePercent.Value > leader.ScorePercent.Value ||
                    (entry.ScorePercent.Value == leader.ScorePercent.Value && entry.Testers > leader.Testers))) leader = entry;
            }
            List<PortWatchToolkitEntry> copiedTools = new List<PortWatchToolkitEntry>();
            if (tools != null) foreach (PortWatchToolkitEntry tool in tools.Entries) copiedTools.Add(tool.Copy());
            bool stale = scores.Data == null || scores.Error != null || registry.Data == null || registry.Error != null;
            string status = scores.Data == null ? "Published Lab scores unavailable; no local score has been estimated." :
                "Published Lab scores; scoring runs hourly. Public checks run at most once per minute. These are project aggregates, not this PC or commit.";
            if (scores.Error != null) status += " Score refresh failed; showing last validated data: " + scores.Error;
            if (registry.Error != null) status += " Build registry refresh failed: " + registry.Error;
            return new PortWatchSnapshot {
                Local = FindEntry(entries, live, LocalRepository, "Local repository not configured"),
                Upstream = FindEntry(entries, live, UpstreamRepository, "Upstream repository not configured"),
                Leader = leader, Entries = entries.ToArray(), CheckedUtc = now,
                LastSuccessfulFetchUtc = scores.SuccessUtc, RegistryLastSuccessfulFetchUtc = registry.SuccessUtc,
                PublishedUtc = feed == null ? (DateTime?)null : feed.PublishedUtc,
                NextRefreshUtc = new DateTime(Math.Min(scores.NextUtc.Ticks, Math.Min(registry.NextUtc.Ticks, toolkit.NextUtc.Ticks)), DateTimeKind.Utc),
                IsStale = stale, StatusMessage = status, ScoreSourceUrl = ScoreUrl, RegistrySourceUrl = RegistryUrl,
                ScoreETag = scores.ETag, ReferenceDescription = feed == null ? "" : feed.Reference,
                Toolkits = copiedTools.ToArray(), ToolkitPublishedUtc = tools == null ? (DateTime?)null : tools.PublishedUtc,
                ToolkitLastSuccessfulFetchUtc = toolkit.SuccessUtc, ToolkitIsStale = tools == null || toolkit.Error != null,
                ToolkitStatusMessage = toolkit.Error == null ? "PortWatch Toolkit catalogue; links only, no automatic downloads or execution." : "Toolkit refresh failed; retaining last validated catalogue: " + toolkit.Error,
                ToolkitSourceUrl = ToolkitUrl
            };
        }
        private static RegistryEntry FindRegistry(List<RegistryEntry> live, string repo)
        {
            if (live == null || String.IsNullOrEmpty(repo)) return null;
            RegistryEntry match = null;
            foreach (RegistryEntry e in live) if (String.Equals(e.Repository, repo, StringComparison.OrdinalIgnoreCase))
            {
                if (match != null) return null; // Ambiguous source entries cannot prove registration.
                match = e;
            }
            return match;
        }
        private static void ApplyRegistry(PortWatchEntry entry, RegistryEntry live)
        {
            if (live == null) return;
            entry.RegistryStatus = live.Status; entry.IsRegistryVerified = true; entry.RegisteredTesters = live.Testers;
            if (entry.PublishedStatus != live.Status) entry.Status = live.Status + " (published: " + entry.PublishedStatus + ")";
        }
        private static PortWatchEntry FindEntry(List<PortWatchEntry> entries, List<RegistryEntry> live, string repo, string emptyMessage)
        {
            PortWatchEntry found = null;
            foreach (PortWatchEntry entry in entries)
                if (!String.IsNullOrEmpty(repo) && String.Equals(entry.Repository, repo, StringComparison.OrdinalIgnoreCase))
                {
                    if (found != null) return Unknown(repo, "Ambiguous published repository entries; unrated");
                    found = entry;
                }
            if (found != null) return found.Copy();
            RegistryEntry registration = FindRegistry(live, repo);
            PortWatchEntry result = Unknown(repo, repo.Length == 0 ? emptyMessage :
                (registration != null ? registration.Status + "; no published Lab score" :
                 (live == null ? "Registration unavailable; unrated" : "Not listed in the public registry; unrated")));
            if (registration != null)
            {
                result.Id = registration.Id; result.Name = registration.Name;
                result.RegistryStatus = registration.Status; result.IsRegistryVerified = true; result.RegisteredTesters = registration.Testers;
            }
            return result;
        }
        private static PortWatchEntry Unknown(string repo, string status)
        {
            return new PortWatchEntry { Name = repo.Length == 0 ? "Local fork" : repo, Repository = repo,
                RepositoryUrl = repo.Length == 0 ? "" : "https://github.com/" + repo, Status = status, Id = "" };
        }

        public static PortWatchNominationDraft CreateNominationDraft(string repository, string executableName, string reason)
        {
            string repo = RequireRepository(repository);
            string exe = (executableName ?? "").Trim();
            string why = (reason ?? "").Trim();
            if (!ExePattern.IsMatch(exe) || exe.Length > 60 || exe.IndexOf("..", StringComparison.Ordinal) >= 0)
                throw new ArgumentException("Executable name must be a basename ending in .exe, with no path.");
            if (why.Length < 20 || why.Length > 500)
                throw new ArgumentException("Nomination reason must contain 20 to 500 characters of supported, public evidence.");
            foreach (char c in why) if (Char.IsControl(c) && c != '\n' && c != '\r' && c != '\t')
                throw new ArgumentException("Nomination reason contains a control character.");
            Dictionary<string, object> body = new Dictionary<string, object>();
            body.Add("repo", repo); body.Add("exeName", exe); body.Add("reason", why);
            return new PortWatchNominationDraft(repo, exe, why, Json().Serialize(body), DateTime.UtcNow, null);
        }

        public PortWatchNominationDraft VerifyNominationDraft(PortWatchNominationDraft draft, CancellationToken cancellationToken)
        {
            if (draft == null || LocalRepository.Length == 0 ||
                !String.Equals(draft.Repository, LocalRepository, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Nomination must match the configured local public repository.");
            if (Interlocked.CompareExchange(ref disposed, 0, 0) != 0) throw new ObjectDisposedException("PortWatchClient");
            using (CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, lifetime.Token))
            {
                RawReply reply = ReadPublic("https://api.github.com/repos/" + draft.Repository, null, null, linked.Token);
                Dictionary<string, object> repo = Obj(Json().DeserializeObject(reply.Text), "GitHub repository");
                if (!String.Equals(Str(Get(repo, "full_name")), draft.Repository, StringComparison.OrdinalIgnoreCase) ||
                    !(Get(repo, "private") is bool) || (bool)Get(repo, "private") ||
                    !(Get(repo, "archived") is bool) || (bool)Get(repo, "archived") ||
                    Count(Get(repo, "size"), "repository size") < 50)
                    throw new InvalidDataException("The repository must be the exact public, unarchived GitHub project with at least 50 KB reported size.");
                return new PortWatchNominationDraft(draft.Repository, draft.ExecutableName, draft.Reason,
                    draft.PayloadJson, draft.CreatedUtc, DateTime.UtcNow);
            }
        }

        public static string SaveNominationOutbox(string path, PortWatchNominationDraft draft)
        {
            if (draft == null) throw new ArgumentNullException("draft");
            Dictionary<string, object> record = DraftRecord(draft);
            record.Add("schemaVersion", "portwatch-nomination-v1");
            record.Add("state", "queued");
            return WriteNewJson(path, record);
        }

        public static PortWatchNominationDraft LoadNominationOutbox(string path, string expectedRepository)
        {
            string expected = RequireRepository(expectedRepository);
            FileInfo info = new FileInfo(path);
            if (!info.Exists || info.Length > 65536) throw new InvalidDataException("Nomination outbox is missing or too large.");
            Dictionary<string, object> record = Obj(Json().DeserializeObject(File.ReadAllText(path, Encoding.UTF8)), "Nomination outbox");
            if (Str(Get(record, "schemaVersion")) != "portwatch-nomination-v1")
                throw new InvalidDataException("Unsupported nomination outbox schema.");
            PortWatchNominationDraft draft = CreateNominationDraft(Str(Get(record, "repository")), Str(Get(record, "executableName")), Str(Get(record, "reason")));
            string payload = Str(Get(record, "payloadJson"));
            string hash = Str(Get(record, "payloadSha256"));
            if (!String.Equals(draft.Repository, expected, StringComparison.OrdinalIgnoreCase) ||
                String.IsNullOrEmpty(payload) || !String.Equals(hash, HashText(payload), StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Nomination repository or payload hash does not match.");
            Dictionary<string, object> body = Obj(Json().DeserializeObject(payload), "Nomination payload");
            if (body.Count != 3 || Str(Get(body, "repo")) != draft.Repository ||
                Str(Get(body, "exeName")) != draft.ExecutableName || Str(Get(body, "reason")) != draft.Reason)
                throw new InvalidDataException("The nomination payload contains different or extra fields.");
            // Stored verification is never an authorization proof after reopening the outbox.
            return new PortWatchNominationDraft(draft.Repository, draft.ExecutableName, draft.Reason, payload,
                RequiredUtc(Get(record, "createdUtc"), "Outbox creation time"), null);
        }

        public static string BeginNominationAttempt(string outboxPath, PortWatchNominationDraft draft)
        {
            if (draft == null || !draft.IsPublicRepositoryVerified || !draft.PublicRepositoryVerifiedUtc.HasValue ||
                DateTime.UtcNow - draft.PublicRepositoryVerifiedUtc.Value > TimeSpan.FromMinutes(15) ||
                draft.PublicRepositoryVerifiedUtc.Value > DateTime.UtcNow.AddMinutes(1))
                throw new InvalidOperationException("A recent public-repository verification is required before submitting.");
            PortWatchNominationDraft saved = LoadNominationOutbox(outboxPath, draft.Repository);
            if (saved.PayloadSha256 != draft.PayloadSha256) throw new InvalidDataException("The queued nomination changed.");
            if (File.Exists(outboxPath + ".result.json")) throw new InvalidOperationException("This nomination already has a result; no automatic replay.");
            Dictionary<string, object> record = DraftRecord(draft);
            record.Add("schemaVersion", "portwatch-nomination-attempt-v1");
            record.Add("state", "attempt-started; outcome-unknown-until-reconciled");
            record.Add("startedUtc", DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture));
            return WriteNewJson(outboxPath + ".attempt.json", record);
        }

        public static string RecordNominationResult(string outboxPath, PortWatchNominationDraft draft,
            string state, string buildId, string serverMessage, int? httpStatus)
        {
            if (draft == null) throw new ArgumentNullException("draft");
            if (state != "submitted" && state != "already-listed" && state != "rejected" && state != "rate-limited" && state != "uncertain")
                throw new ArgumentException("Unknown nomination result state.");
            PortWatchNominationDraft saved = LoadNominationOutbox(outboxPath, draft.Repository);
            if (saved.PayloadSha256 != draft.PayloadSha256) throw new InvalidDataException("The queued nomination changed.");
            if (state != "already-listed")
            {
                string attemptPath = outboxPath + ".attempt.json";
                FileInfo attemptFile = new FileInfo(attemptPath);
                if (!attemptFile.Exists || attemptFile.Length > 65536)
                    throw new InvalidOperationException("No valid durable submission attempt exists.");
                Dictionary<string, object> attempt = Obj(Json().DeserializeObject(File.ReadAllText(attemptPath, Encoding.UTF8)), "Nomination attempt");
                if (Str(Get(attempt, "schemaVersion")) != "portwatch-nomination-attempt-v1" ||
                    Str(Get(attempt, "payloadSha256")) != draft.PayloadSha256 ||
                    Str(Get(attempt, "repository")) != draft.Repository)
                    throw new InvalidDataException("Submission attempt does not match this nomination.");
            }
            Dictionary<string, object> record = new Dictionary<string, object>();
            record.Add("schemaVersion", "portwatch-nomination-result-v1"); record.Add("state", state);
            record.Add("repository", draft.Repository); record.Add("payloadSha256", draft.PayloadSha256);
            record.Add("recordedUtc", DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture));
            record.Add("buildId", CleanText(buildId, 160)); record.Add("message", CleanText(serverMessage, 600));
            record.Add("httpStatus", httpStatus);
            return WriteNewJson(outboxPath + ".result.json", record);
        }

        private static Dictionary<string, object> DraftRecord(PortWatchNominationDraft draft)
        {
            Dictionary<string, object> record = new Dictionary<string, object>();
            record.Add("repository", draft.Repository); record.Add("executableName", draft.ExecutableName);
            record.Add("reason", draft.Reason); record.Add("payloadJson", draft.PayloadJson);
            record.Add("payloadSha256", draft.PayloadSha256);
            record.Add("createdUtc", draft.CreatedUtc.ToString("o", CultureInfo.InvariantCulture));
            record.Add("publicRepositoryVerifiedUtc", draft.PublicRepositoryVerifiedUtc.HasValue ?
                draft.PublicRepositoryVerifiedUtc.Value.ToString("o", CultureInfo.InvariantCulture) : null);
            return record;
        }
        private static string WriteNewJson(string path, Dictionary<string, object> record)
        {
            string full = Path.GetFullPath(path);
            string directory = Path.GetDirectoryName(full);
            if (!Directory.Exists(directory)) Directory.CreateDirectory(directory);
            byte[] bytes = new UTF8Encoding(false).GetBytes(Json().Serialize(record));
            using (FileStream file = new FileStream(full, FileMode.CreateNew, FileAccess.Write, FileShare.Read))
            { file.Write(bytes, 0, bytes.Length); file.Flush(true); }
            return full;
        }
        internal static string HashText(string text)
        {
            using (SHA256 sha = SHA256.Create())
            {
                byte[] bytes = sha.ComputeHash(Encoding.UTF8.GetBytes(text));
                return BitConverter.ToString(bytes).Replace("-", "");
            }
        }

        // Same production parsers/ranking, no network. Used by the focused external verification harness.
        internal static PortWatchSnapshot ParseFixture(string communityJson, string registryJson, string toolkitJson,
            string localRepo, string upstreamRepo)
        {
            using (PortWatchClient client = new PortWatchClient(localRepo, upstreamRepo))
            {
                client.scores.Data = ParseCommunity(communityJson); client.scores.SuccessUtc = DateTime.UtcNow;
                client.registry.Data = ParseRegistry(registryJson); client.registry.SuccessUtc = DateTime.UtcNow;
                client.toolkit.Data = ParseToolkit(toolkitJson); client.toolkit.SuccessUtc = DateTime.UtcNow;
                return client.Snapshot(DateTime.UtcNow);
            }
        }
    }
}
