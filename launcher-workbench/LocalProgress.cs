// Local goal progress, not a PortWatch community rating.
// Model: 10*verified readiness + 30*contiguous observed milestones/5
//      + 60*qualified native gameplay FPS/120. Unknown is never measured zero.
// The trusted controller supplies evidence facts; this calculator verifies their
// file hashes, exact subject/run bindings, timing, and admissibility. It cannot
// independently judge an image or certify that a human actually controlled a game.
// C#5 / .NET Framework4.x; reference System.Web.Extensions.dll.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace PortWatchWorkbench
{
    public sealed class LocalProgressItem
    {
        public string Id { get; set; }
        public string Label { get; set; }
        public string State { get; set; }
        public string Reason { get; set; }
        public string EvidenceSummary { get; set; }
        public double CreditPercent { get; set; }
        public string ObservedUtc { get; set; }
        public string[] EvidencePaths { get; set; }
        internal string RunId, Creation;
        internal int NativePid;
        internal double DurationSeconds;
        internal DateTime? Observed;
    }

    public sealed class LocalProgressSnapshot
    {
        public string ModelId { get; set; }
        public string ScopeLabel { get; set; }
        public double ScorePercent { get; set; }
        public double EvidenceCoveragePercent { get; set; }
        public string UpdatedUtc { get; set; }
        public string Status { get; set; }
        public string EvidenceSummary { get; set; }
        public string CandidateLabel { get; set; }
        public string RuntimeSha256 { get; set; }
        public string CandidateCommit { get; set; }
        public string ProfileSha256 { get; set; }
        public string HardwareId { get; set; }
        public string Repository { get; set; }
        public double ReadinessCreditPercent { get; set; }
        public double MilestoneCreditPercent { get; set; }
        public double NativeCreditPercent { get; set; }
        public double? NativeGameplayFps { get; set; }
        public double? Native120ProgressPercent { get; set; }
        public bool NativeGoalReached { get; set; }
        public bool ScoreIsApproximate { get; set; }
        public string PerformanceWindowEndUtc { get; set; }
        public string PerformanceRunId { get; set; }
        public string MeasurementKind { get; set; }
        public string[] MissingEvidence { get; set; }
        public string[] PerformanceEvidencePaths { get; set; }
        public LocalProgressItem[] Readiness { get; set; }
        public LocalProgressItem[] Milestones { get; set; }
    }

    public static class LocalProgressCalculator
    {
        public const string ModelId = "workbench-local-v1";
        public const double TargetNativeFps = 120.0;
        private const long MaximumFileBytes = 16 * 1024 * 1024;
        private static readonly string[] ReadinessIds = { "ui", "telemetry", "ownership", "warm", "data-tools" };
        private static readonly string[] ReadinessLabels = {
            "Launcher UI qualified", "Telemetry parser qualified", "Owned lifecycle qualified",
            "Private warm completed", "Public data and Toolkit qualified" };
        private static readonly string[] MilestoneIds = {
            "runtime-launched", "visible-output", "world", "control", "sustained-gameplay" };
        private static readonly string[] MilestoneLabels = {
            "Runtime launched", "Visible game output", "Real 3D world",
            "Character or camera control", "Validated gameplay for at least 60 seconds" };

        private sealed class Subject
        {
            internal string Runtime, Commit, Profile, Hardware, Label, Repository;
        }
        private sealed class Window
        {
            internal string RunId, Creation, Kind;
            internal int Pid;
            internal DateTime Start, End;
            internal double Fps;
            internal bool Approximate;
            internal string[] Paths;
        }

        public static LocalProgressSnapshot EvaluateJson(string json, string[] allowedEvidenceRoots)
        {
            if (json == null || json.Length > 1048576) throw new InvalidDataException("Local progress input is missing or too large.");
            JavaScriptSerializer serializer = Serializer();
            Dictionary<string, object> input = Object(serializer.DeserializeObject(json), "input");
            if (Integer(Value(input, "schemaVersion"), "schemaVersion") != 1 ||
                Text(input, "modelId") != ModelId ||
                Numeric(Value(input, "targetNativeFps"), "targetNativeFps") != TargetNativeFps)
                throw new InvalidDataException("Unsupported local progress schema, model or target.");
            Subject subject = ReadSubject(Object(Value(input, "subject"), "subject"));
            ProofReader proofs = new ProofReader(allowedEvidenceRoots);
            DateTime now = DateTime.UtcNow;
            List<string> missing = new List<string>();
            Dictionary<string, Dictionary<string, object>> readiness = Rows(input, "readiness", ReadinessIds);
            Dictionary<string, Dictionary<string, object>> milestones = Rows(input, "milestones", MilestoneIds);
            LocalProgressItem[] r = new LocalProgressItem[5], m = new LocalProgressItem[5];
            int readinessKnown = 0, readinessPassed = 0, milestoneKnown = 0, contiguous = 0;
            for (int i = 0; i < 5; i++)
            {
                Dictionary<string, object> row;
                readiness.TryGetValue(ReadinessIds[i], out row);
                r[i] = EvaluateItem(row, ReadinessIds[i], ReadinessLabels[i], subject, proofs, now, true);
                if (r[i].State != "unknown") readinessKnown++;
                if (r[i].State == "verified") { readinessPassed++; r[i].CreditPercent = 2; }
                else missing.Add(r[i].Label + ": " + r[i].Reason);
                milestones.TryGetValue(MilestoneIds[i], out row);
                m[i] = EvaluateItem(row, MilestoneIds[i], MilestoneLabels[i], subject, proofs, now, false);
            }
            // Sustained gameplay must be one continuous observed run even before an FPS window is supplied.
            if (m[4].State == "verified")
            {
                bool coherent = m[2].State == "verified" && m[3].State == "verified";
                foreach (int i in new int[] { 2, 3 })
                    coherent &= m[i].RunId == m[4].RunId && m[i].NativePid == m[4].NativePid &&
                        m[i].Creation == m[4].Creation;
                try
                {
                    DateTime beginning = m[4].Observed.Value.AddSeconds(-m[4].DurationSeconds);
                    coherent &= beginning >= CreatedAt(m[4].Creation) &&
                        beginning >= m[2].Observed && beginning >= m[3].Observed;
                }
                catch (ArgumentOutOfRangeException) { coherent = false; }
                if (!coherent)
                {
                    m[4].State = "unknown";
                    m[4].Reason = "Sustained gameplay must follow verified world/control in the same native run for its full interval.";
                }
            }
            foreach (LocalProgressItem item in m) if (item.State != "unknown") milestoneKnown++;
            bool chain = true;
            for (int i = 0; i < 5; i++)
            {
                if (chain && m[i].State == "verified") { contiguous++; m[i].CreditPercent = 6; }
                else
                {
                    chain = false;
                    missing.Add(m[i].Label + ": " + (m[i].State == "verified" ?
                        "observed, but an earlier milestone is unverified" : m[i].Reason));
                }
            }

            object[] rawWindows = Array(input, "nativeWindows");
            if (rawWindows.Length > 100) throw new InvalidDataException("Too many native windows.");
            Window latest = null;
            List<string> windowRejections = new List<string>();
            foreach (object raw in rawWindows)
            {
                try
                {
                    Window candidate = EvaluateWindow(Object(raw, "native window"), subject, proofs, m, contiguous, now);
                    if (latest == null || candidate.End > latest.End) latest = candidate;
                    // On identical end times retain input order; never choose by FPS.
                }
                catch (EvidenceException error) { windowRejections.Add(error.Message); }
            }
            if (latest == null)
            {
                missing.Add(rawWindows.Length == 0 ? "Native gameplay: no closed, qualified interval supplied." :
                    "Native gameplay: no supplied interval qualified.");
                missing.AddRange(windowRejections);
            }
            double readinessCredit = 2.0 * readinessPassed;
            double milestoneCredit = 6.0 * contiguous;
            double nativeCredit = latest == null ? 0 : 60.0 * Math.Min(1.0, latest.Fps / TargetNativeFps);
            bool reached = latest != null && !latest.Approximate && latest.Fps >= TargetNativeFps && contiguous == 5;
            double score = Round(readinessCredit + milestoneCredit + nativeCredit);
            if (score >= 100 && !reached) score = 99.9; // Rounded captions / just-below-target values cannot certify 120.
            double coverage = Round(2.0 * readinessKnown + 6.0 * milestoneKnown + (latest == null ? 0 : 60));
            string status = latest == null ? "Verified milestone credit; native gameplay performance is unmeasured." :
                (latest.Approximate ? "Local score uses an explicitly approximate native-caption interval." :
                 (reached ? "The local native 120 FPS goal is evidenced for this qualified profile and interval." :
                  "Local score uses the latest qualified native gameplay interval."));
            return new LocalProgressSnapshot {
                ModelId = ModelId, ScopeLabel = "LOCAL GOAL SCORE / 1 RIG - not a PortWatch rating",
                ScorePercent = score, EvidenceCoveragePercent = coverage, UpdatedUtc = Iso(now),
                Status = status,
                EvidenceSummary = readinessPassed.ToString(CultureInfo.InvariantCulture) + "/5 tooling groups; " +
                    contiguous.ToString(CultureInfo.InvariantCulture) + "/5 contiguous milestones. " +
                    "Unknown earns no verified credit. Coverage describes evaluated model weight, not statistical confidence. " +
                    "100 is this native-FPS goal under the named profile, not full-game or graphical-fidelity completion.",
                CandidateLabel = subject.Label, RuntimeSha256 = subject.Runtime, CandidateCommit = subject.Commit,
                ProfileSha256 = subject.Profile, HardwareId = subject.Hardware, Repository = subject.Repository,
                ReadinessCreditPercent = readinessCredit, MilestoneCreditPercent = milestoneCredit,
                NativeCreditPercent = Round(nativeCredit), NativeGameplayFps = latest == null ? (double?)null : latest.Fps,
                Native120ProgressPercent = latest == null ? (double?)null : Round(100 * Math.Min(1.0, latest.Fps / TargetNativeFps)),
                NativeGoalReached = reached, ScoreIsApproximate = latest != null && latest.Approximate,
                PerformanceWindowEndUtc = latest == null ? null : Iso(latest.End),
                PerformanceRunId = latest == null ? null : latest.RunId, MeasurementKind = latest == null ? null : latest.Kind,
                MissingEvidence = missing.ToArray(), PerformanceEvidencePaths = latest == null ? new string[0] : latest.Paths,
                Readiness = r, Milestones = m
            };
        }

        private static LocalProgressItem EvaluateItem(Dictionary<string, object> row, string id, string label,
            Subject subject, ProofReader proofs, DateTime now, bool readiness)
        {
            LocalProgressItem item = new LocalProgressItem { Id = id, Label = label, State = "unknown",
                Reason = "No qualified evidence supplied.", EvidenceSummary = "", EvidencePaths = new string[0] };
            if (row == null) return item;
            item.EvidenceSummary = Clean(Text(row, "summary"), 800);
            string state = Text(row, "state");
            if (state == "unknown") { item.Reason = item.EvidenceSummary.Length == 0 ? item.Reason : item.EvidenceSummary; return item; }
            try
            {
                if (state != "verified" && state != "failed") throw new EvidenceException("Unknown evidence state.");
                RequireFalse(row, "synthetic");
                MatchSubject(row, subject, readiness);
                DateTime observed = Date(Value(row, readiness ? "completedUtc" : "observedUtc"), "evidence time");
                if (observed > now.AddMinutes(1)) throw new EvidenceException("Evidence time is in the future.");
                item.EvidencePaths = proofs.Check(Array(row, "evidence"), false, !readiness);
                if (readiness) proofs.Check(Array(row, "components"), true, false);
                else
                {
                    item.RunId = RunId(row); item.NativePid = Pid(row); item.Creation = Creation(row);
                    if (observed < CreatedAt(item.Creation).AddSeconds(-1))
                        throw new EvidenceException("Observation predates the native process.");
                    if (id == "sustained-gameplay")
                    {
                        item.DurationSeconds = Numeric(Value(row, "durationSeconds"), "sustained duration");
                        if (item.DurationSeconds < 60 || item.DurationSeconds > 86400)
                            throw new EvidenceException("Sustained gameplay evidence must cover 60 seconds to 24 hours.");
                    }
                }
                item.Observed = observed; item.ObservedUtc = Iso(observed);
                item.State = state; item.Reason = state == "verified" ? "Bound evidence verified." : "Observed failed qualification; no credit.";
            }
            catch (EvidenceException error) { item.Reason = error.Message; }
            return item;
        }

        private static Window EvaluateWindow(Dictionary<string, object> row, Subject subject, ProofReader proofs,
            LocalProgressItem[] milestones, int contiguous, DateTime now)
        {
            RequireFalse(row, "synthetic");
            MatchSubject(row, subject, false);
            string run = RunId(row), creation = Creation(row); int pid = Pid(row);
            if (contiguous != 5) throw new EvidenceException("Gameplay ladder is not fully and contiguously verified.");
            foreach (int i in new int[] { 2, 3, 4 })
                if (milestones[i].RunId != run || milestones[i].NativePid != pid || milestones[i].Creation != creation)
                    throw new EvidenceException("World/control/sustained proofs do not belong to this exact native run.");
            DateTime start = Date(Value(row, "startUtc"), "window start");
            DateTime end = Date(Value(row, "endUtc"), "window end");
            DateTime finished = Date(Value(row, "finishedUtc"), "run finish");
            double seconds = (end - start).TotalSeconds;
            if (seconds < 60 || seconds > 86400 || start < CreatedAt(creation) || finished < end || finished > now.AddMinutes(1))
                throw new EvidenceException("Native interval is shorter than 60 seconds, unfinished, or temporally invalid.");
            if (milestones[2].Observed > start || milestones[3].Observed > start)
                throw new EvidenceException("World and control must be observed before the measured interval.");
            if (milestones[4].Observed < end || milestones[4].Observed > finished)
                throw new EvidenceException("Sustained proof does not cover the closed measured interval.");
            foreach (string key in new string[] { "closureComplete", "normalRuntimeUnchanged", "normalProfileUnchanged",
                "sourceUnchanged", "gameplayValidated", "controlValidated", "profileVerifiedForWindow" }) RequireTrue(row, key);
            string[] paths = proofs.Check(Array(row, "evidence"), false, true);
            proofs.RequireClosedRun(paths, subject, run, pid, creation, finished);
            string kind = Text(row, "measurementKind");
            double fps; bool approximate;
            if (kind == "native-frame-counts")
            {
                double frames = Numeric(Value(row, "nativeFrames"), "native frame count");
                if (frames < 0 || frames != Math.Floor(frames) || frames > 1000000000000.0)
                    throw new EvidenceException("Native frame count is invalid.");
                fps = frames / seconds; approximate = false;
            }
            else if (kind == "rounded-caption-approximation")
            {
                fps = Numeric(Value(row, "nativeFps"), "native caption average"); approximate = true;
            }
            else throw new EvidenceException("Unsupported measurement kind; FG/vendor display arithmetic is not native-FPS evidence.");
            if (fps < 0 || fps > 10000) throw new EvidenceException("Native FPS is outside the accepted numeric range.");
            return new Window { RunId = run, Pid = pid, Creation = creation, Start = start, End = end,
                Fps = fps, Approximate = approximate, Kind = kind, Paths = paths };
        }

        public static string SerializeSnapshot(LocalProgressSnapshot s)
        {
            if (s == null) throw new ArgumentNullException("s");
            return Serializer().Serialize(new {
                modelId=s.ModelId, scopeLabel=s.ScopeLabel, scorePercent=s.ScorePercent,
                evidenceCoveragePercent=s.EvidenceCoveragePercent, updatedUtc=s.UpdatedUtc,
                status=s.Status, evidenceSummary=s.EvidenceSummary, candidateLabel=s.CandidateLabel,
                runtimeSha256=s.RuntimeSha256,candidateCommit=s.CandidateCommit,profileSha256=s.ProfileSha256,
                hardwareId=s.HardwareId,repository=s.Repository,readinessCreditPercent=s.ReadinessCreditPercent,
                milestoneCreditPercent=s.MilestoneCreditPercent,nativeCreditPercent=s.NativeCreditPercent,
                nativeGameplayFps=s.NativeGameplayFps,native120ProgressPercent=s.Native120ProgressPercent,
                nativeGoalReached=s.NativeGoalReached,scoreIsApproximate=s.ScoreIsApproximate,
                performanceWindowEndUtc=s.PerformanceWindowEndUtc,performanceRunId=s.PerformanceRunId,
                measurementKind=s.MeasurementKind,missingEvidence=s.MissingEvidence,
                performanceEvidencePaths=s.PerformanceEvidencePaths,
                readiness=Items(s.Readiness),milestones=Items(s.Milestones)
            });
        }
        private static object[] Items(LocalProgressItem[] items)
        {
            List<object> values = new List<object>();
            foreach(LocalProgressItem i in items) values.Add(new { id=i.Id,label=i.Label,state=i.State,
                reason=i.Reason,evidenceSummary=i.EvidenceSummary,creditPercent=i.CreditPercent,
                observedUtc=i.ObservedUtc,evidencePaths=i.EvidencePaths });
            return values.ToArray();
        }
        private sealed class EvidenceException : IOException
        { internal EvidenceException(string message) : base(message) { } }

        private sealed class ProofReader
        {
            private readonly List<string> roots = new List<string>();
            private readonly Dictionary<string, string> checkedHashes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            private readonly Dictionary<string, Dictionary<string, object>> jsonBodies =
                new Dictionary<string, Dictionary<string, object>>(StringComparer.OrdinalIgnoreCase);
            private int files;
            private long bytes;
            internal ProofReader(string[] allowed)
            {
                foreach (string root in allowed ?? new string[0])
                {
                    string full = SafePath(root);
                    if (!Directory.Exists(full)) throw new InvalidDataException("An evidence root does not exist.");
                    roots.Add(full.TrimEnd(Path.DirectorySeparatorChar));
                }
            }
            internal string[] Check(object[] references, bool component, bool forbidSynthetic)
            {
                if (references.Length == 0 || references.Length > 16)
                    throw new EvidenceException(component ? "Current component hashes are missing." : "Source evidence is missing.");
                List<string> paths = new List<string>();
                foreach (object raw in references)
                {
                    Dictionary<string, object> r = Object(raw, "evidence reference");
                    string hash = Text(r, "sha256");
                    if (!IsHash(hash)) throw new EvidenceException("Evidence SHA256 is invalid.");
                    string path;
                    try { path = SafePath(Text(r, "path")); }
                    catch (Exception) { throw new EvidenceException("Evidence path is not an explicit local path."); }
                    bool within = false;
                    foreach (string root in roots)
                        if (path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) { within = true; break; }
                    if (!within) throw new EvidenceException("Evidence is outside the allowed project roots.");
                    string extension = Path.GetExtension(path).ToLowerInvariant();
                    if (!component && extension != ".json" && extension != ".png" && extension != ".jpg" && extension != ".jpeg")
                        throw new EvidenceException("Evidence must be a bounded JSON receipt or observed image; use a derived receipt for large logs.");
                    string actual;
                    if (!checkedHashes.TryGetValue(path, out actual))
                    {
                        try
                        {
                            FileInfo before = new FileInfo(path);
                            if (!before.Exists || before.Length > MaximumFileBytes) throw new EvidenceException("Evidence file is missing or exceeds 16 MiB.");
                            if (++files > 128 || (bytes += before.Length) > 64 * 1024 * 1024)
                                throw new EvidenceException("Evidence set exceeds the bounded verification budget.");
                            long length = before.Length; DateTime stamp = before.LastWriteTimeUtc;
                            using (FileStream file = new FileStream(path, FileMode.Open, FileAccess.Read,
                                FileShare.ReadWrite | FileShare.Delete))
                            using (SHA256 sha = SHA256.Create())
                            {
                                if (extension == ".json")
                                {
                                    if (length > 1048576) throw new EvidenceException("JSON proof exceeds one MiB; use a bounded derived receipt.");
                                    byte[] content = new byte[(int)length];
                                    int offset = 0;
                                    while (offset < content.Length)
                                    {
                                        int got = file.Read(content, offset, content.Length - offset);
                                        if (got == 0) throw new EvidenceException("JSON proof was shortened during verification.");
                                        offset += got;
                                    }
                                    if (file.ReadByte() != -1) throw new EvidenceException("JSON proof grew during verification.");
                                    actual = BitConverter.ToString(sha.ComputeHash(content)).Replace("-", "");
                                    string bodyText = new UTF8Encoding(false, true).GetString(content).TrimStart('\uFEFF');
                                    jsonBodies[path] = Serializer().DeserializeObject(bodyText) as Dictionary<string, object>;
                                }
                                else actual = BitConverter.ToString(sha.ComputeHash(file)).Replace("-", "");
                            }
                            FileInfo after = new FileInfo(path);
                            if (!after.Exists || after.Length != length || after.LastWriteTimeUtc != stamp)
                                throw new EvidenceException("Evidence changed during verification.");
                            checkedHashes.Add(path, actual);
                        }
                        catch (EvidenceException) { throw; }
                        catch (Exception) { throw new EvidenceException("Evidence file could not be read."); }
                    }
                    if (!String.Equals(actual, hash, StringComparison.OrdinalIgnoreCase))
                        throw new EvidenceException("Evidence or component hash does not match.");
                    if (forbidSynthetic && extension == ".json")
                    {
                        try
                        {
                            // Only obvious fixture markers are rejected here; the producer still owns semantic qualification.
                            Dictionary<string, object> body;
                            jsonBodies.TryGetValue(path, out body);
                            if (body != null && (True(body, "synthetic") || True(body, "Synthetic") || True(body, "fixturesOnly")))
                                throw new EvidenceException("Synthetic fixture receipts cannot establish gameplay progress.");
                        }
                        catch (EvidenceException) { throw; }
                        catch (Exception) { throw new EvidenceException("Gameplay receipt JSON could not be verified."); }
                    }
                    paths.Add(path);
                }
                return paths.ToArray();
            }
            internal void RequireClosedRun(string[] paths, Subject subject, string run, int pid, string creation, DateTime finished)
            {
                foreach (string path in paths)
                {
                    Dictionary<string, object> body;
                    if (!jsonBodies.TryGetValue(path, out body) || body == null || Text(body, "runId") != run) continue;
                    try
                    {
                        if (Integer(Value(body, "schemaVersion"), "run schema") != 1 ||
                            Pid(body) != pid || Creation(body) != creation ||
                            Date(Value(body, "finishedUtc"), "receipt finish") != finished) continue;
                        Dictionary<string, object> candidate = Object(Value(body, "candidate"), "run candidate");
                        if (!String.Equals(Text(candidate, "sha256"), subject.Runtime, StringComparison.OrdinalIgnoreCase) ||
                            !String.Equals(Text(candidate, "commit"), subject.Commit, StringComparison.OrdinalIgnoreCase)) continue;
                        foreach (string key in new string[] { "complete", "closureComplete", "normalRuntimeUnchanged",
                            "normalProfileUnchanged", "sourceUnchanged" }) RequireTrue(body, key);
                        if (Value(body, "error") != null || Numeric(Value(body, "nativeExitCode"), "native exit") != 0 ||
                            Numeric(Value(body, "activeAfterDrain"), "remaining owned processes") != 0) continue;
                        return;
                    }
                    catch (IOException) { }
                }
                throw new EvidenceException("A matching positive finished controller run receipt is required for native-FPS credit.");
            }
            private static string SafePath(string path)
            {
                if (String.IsNullOrWhiteSpace(path) || !Path.IsPathRooted(path) || path.StartsWith(@"\\", StringComparison.Ordinal))
                    throw new InvalidDataException("An explicit local evidence path is required.");
                string full = Path.GetFullPath(path);
                string at = full;
                while (!String.IsNullOrEmpty(at))
                {
                    if (File.Exists(at) || Directory.Exists(at))
                        if ((File.GetAttributes(at) & FileAttributes.ReparsePoint) != 0)
                            throw new InvalidDataException("Evidence links/junctions are not accepted.");
                    at = Path.GetDirectoryName(at);
                }
                return full;
            }
        }

        private static Subject ReadSubject(Dictionary<string, object> s)
        {
            string runtime=Text(s,"runtimeSha256"),commit=Text(s,"candidateCommit"),profile=Text(s,"profileSha256"),hardware=Text(s,"hardwareId");
            if (!IsHash(runtime) || !IsHash(profile) || !Regex.IsMatch(commit ?? "", "^[0-9a-fA-F]{40}$") ||
                String.IsNullOrWhiteSpace(hardware) || hardware.Length > 200)
                throw new InvalidDataException("Subject runtime, commit, profile or hardware identity is invalid.");
            return new Subject { Runtime=runtime.ToUpperInvariant(),Commit=commit.ToLowerInvariant(),
                Profile=profile.ToUpperInvariant(),Hardware=hardware,Label=Clean(Text(s,"candidateLabel"),200),
                Repository=Clean(Text(s,"repository"),160) };
        }
        private static void MatchSubject(Dictionary<string, object> row, Subject s, bool readiness)
        {
            if (!String.Equals(Text(row,"runtimeSha256"),s.Runtime,StringComparison.OrdinalIgnoreCase) ||
                !String.Equals(Text(row,"candidateCommit"),s.Commit,StringComparison.OrdinalIgnoreCase))
                throw new EvidenceException("Evidence belongs to a different runtime or commit.");
            if (!readiness && (!String.Equals(Text(row,"profileSha256"),s.Profile,StringComparison.OrdinalIgnoreCase) ||
                !String.Equals(Text(row,"hardwareId"),s.Hardware,StringComparison.Ordinal)))
                throw new EvidenceException("Evidence belongs to a different profile or hardware.");
        }
        private static Dictionary<string, Dictionary<string, object>> Rows(Dictionary<string, object> input,string name,string[] permitted)
        {
            Dictionary<string, Dictionary<string, object>> result = new Dictionary<string, Dictionary<string, object>>(StringComparer.Ordinal);
            foreach(object raw in Array(input,name))
            {
                Dictionary<string,object> row=Object(raw,name);string id=Text(row,"id");
                if(System.Array.IndexOf(permitted,id)<0 || result.ContainsKey(id ?? ""))
                    throw new InvalidDataException("Unknown or duplicated "+name+" ID.");
                result.Add(id,row);
            }
            return result;
        }
        private static string RunId(Dictionary<string,object> row)
        {
            string run=Text(row,"runId");
            if(!Regex.IsMatch(run??"","^[0-9a-f]{32}$"))throw new EvidenceException("Run identity is missing or invalid.");
            return run;
        }
        private static int Pid(Dictionary<string,object> row)
        {
            double value=Numeric(Value(row,"nativePid"),"native PID");
            if(value<1 || value>Int32.MaxValue || value!=Math.Floor(value))throw new EvidenceException("Native PID is invalid.");
            return (int)value;
        }
        private static string Creation(Dictionary<string,object> row)
        {
            string value=Text(row,"nativeCreationFileTime");long parsed;
            if(!Int64.TryParse(value,NumberStyles.None,CultureInfo.InvariantCulture,out parsed)||parsed<=0)
                throw new EvidenceException("Native process creation identity is missing.");
            return value;
        }
        private static DateTime CreatedAt(string fileTime)
        {
            try { return DateTime.FromFileTimeUtc(Int64.Parse(fileTime, CultureInfo.InvariantCulture)); }
            catch (ArgumentOutOfRangeException) { throw new EvidenceException("Native process creation time is invalid."); }
        }
        private static object Value(Dictionary<string,object> o,string k){object v;return o.TryGetValue(k,out v)?v:null;}
        private static string Text(Dictionary<string,object> o,string k){return Value(o,k) as string;}
        private static bool True(Dictionary<string,object> o,string k){object v=Value(o,k);return v is bool&&(bool)v;}
        private static void RequireTrue(Dictionary<string,object> o,string k){if(!True(o,k))throw new EvidenceException(k+" has not been positively verified.");}
        private static void RequireFalse(Dictionary<string,object> o,string k){object v=Value(o,k);if(!(v is bool)||(bool)v)throw new EvidenceException(k+" must explicitly be false.");}
        private static Dictionary<string,object> Object(object o,string context)
        {var d=o as Dictionary<string,object>;if(d==null)throw new InvalidDataException(context+" must be an object.");return d;}
        private static object[] Array(Dictionary<string,object> o,string key)
        {object v=Value(o,key);if(v==null)return new object[0];var a=v as object[];if(a==null)throw new InvalidDataException(key+" must be an array.");return a;}
        private static double Numeric(object o,string name)
        {
            if(!(o is int||o is long||o is double||o is decimal||o is float))throw new EvidenceException(name+" is missing or nonnumeric.");
            double n=Convert.ToDouble(o,CultureInfo.InvariantCulture);
            if(Double.IsNaN(n)||Double.IsInfinity(n))throw new EvidenceException(name+" must be finite.");
            return n;
        }
        private static int Integer(object o,string name)
        {double n=Numeric(o,name);if(n!=Math.Floor(n)||n<Int32.MinValue||n>Int32.MaxValue)throw new InvalidDataException(name+" must be an integer.");return (int)n;}
        private static DateTime Date(object o,string name)
        {
            DateTimeOffset d;
            if(!(o is string)||!DateTimeOffset.TryParse((string)o,CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal|DateTimeStyles.AdjustToUniversal,out d))
                throw new EvidenceException(name+" is missing or invalid.");
            return d.UtcDateTime;
        }
        private static bool IsHash(string s){return Regex.IsMatch(s??"","^[0-9a-fA-F]{64}$");}
        private static string Iso(DateTime d){return d.ToUniversalTime().ToString("o",CultureInfo.InvariantCulture);}
        private static string Clean(string s,int max)
        {if(s==null)return "";StringBuilder b=new StringBuilder();foreach(char c in s){if(!Char.IsControl(c))b.Append(c);if(b.Length>=max)break;}return b.ToString();}
        private static double Round(double value){return Math.Round(value,1,MidpointRounding.AwayFromZero);}
        private static JavaScriptSerializer Serializer(){return new JavaScriptSerializer{MaxJsonLength=1048576,RecursionLimit=64};}
    }
}
