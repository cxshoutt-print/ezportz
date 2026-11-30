// Optional, nomination-only WebView2 bridge. C# 5; no SDK assembly reference is required.
// Microsoft API and security guidance:
// https://learn.microsoft.com/microsoft-edge/webview2/concepts/security
// https://learn.microsoft.com/microsoft-edge/webview2/concepts/threading-model
// https://learn.microsoft.com/microsoft-edge/webview2/concepts/distribution
// https://learn.microsoft.com/dotnet/api/microsoft.web.webview2.core.corewebview2environment.setloaderdllfolderpath
//
// The browser retains its own cookies. This file never reads cookies, tokens, passwords,
// the OAuth callback query, or another browser's profile. Only a single validated nomination
// is sent. There is no generic HTTP proxy, endorsement, benchmark-report, or cookie API.
// An attempt receipt is created before POST injection. An interrupted attempt is never retried
// automatically. Closing this browser has no connection to game/controller process lifetime.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Win32;

namespace PortWatchWorkbench
{
    public sealed class PortWatchBridgeStatusEventArgs : EventArgs
    {
        public string State { get; private set; }
        public string Message { get; private set; }
        public string BuildId { get; private set; }
        public string PayloadSha256 { get; private set; }
        public int? HttpStatus { get; private set; }
        public bool NeedsRepositoryRecheck { get; private set; }
        public bool PostAttempted { get; private set; }
        public bool OutcomeUncertain { get; private set; }
        public DateTime Utc { get; private set; }

        internal PortWatchBridgeStatusEventArgs(string state, string message, string buildId,
            string hash, int? httpStatus, bool recheck, bool attempted, bool uncertain)
        {
            State = state; Message = message; BuildId = buildId; PayloadSha256 = hash;
            HttpStatus = httpStatus; NeedsRepositoryRecheck = recheck;
            PostAttempted = attempted; OutcomeUncertain = uncertain; Utc = DateTime.UtcNow;
        }
    }

    public sealed class PortWatchBrowserBridge : IDisposable
    {
        private const string LabUrl = "https://portwatch-vi.xyz/lab/#nominate";
        private const string RuntimeKey =
            @"SOFTWARE\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}";
        private static readonly object SdkGate = new object();
        private static string configuredLoaderDirectory;
        private readonly int uiThread;
        private readonly string sdkDirectory, userDataDirectory;
        private readonly Dictionary<string, string> expectedHashes;
        private readonly List<FileStream> pins = new List<FileStream>();
        private readonly List<EventHook> hooks = new List<EventHook>();
        private readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = 8192 };
        private readonly System.Windows.Forms.Timer deadlineTimer;
        private Assembly coreAssembly, formsAssembly;
        private Form form;
        private Control view;
        private Label statusLabel;
        private object core;
        private bool disposed, autoEnabled;
        private int browserGeneration;
        private Operation operation;

        public event EventHandler<PortWatchBridgeStatusEventArgs> StatusChanged;
        public bool IsAvailable { get; private set; }
        public string UnavailableReason { get; private set; }
        // UI-thread observation only; never reads or removes a durable attempt.
        public bool HasQueuedNomination { get { return operation != null; } }

        private sealed class EventHook
        {
            internal object Target;
            internal EventInfo Event;
            internal Delegate Handler;
        }

        private sealed class Operation
        {
            internal PortWatchNominationDraft Draft;
            internal string OutboxPath, Nonce, Phase;
            internal bool RootQualified, AttemptRecorded, ReconcileOnly;
            internal DateTime DeadlineUtc;
        }

        public PortWatchBrowserBridge(string sdkDirectory, string userDataDirectory,
            string coreSha256, string winFormsSha256, string loaderSha256)
        {
            uiThread = Thread.CurrentThread.ManagedThreadId;
            expectedHashes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            expectedHashes.Add("Microsoft.Web.WebView2.Core.dll", coreSha256);
            expectedHashes.Add("Microsoft.Web.WebView2.WinForms.dll", winFormsSha256);
            expectedHashes.Add("WebView2Loader.dll", loaderSha256);
            deadlineTimer = new System.Windows.Forms.Timer { Interval = 1000 };
            deadlineTimer.Tick += OnDeadline;
            try
            {
                this.sdkDirectory = LocalPath(sdkDirectory);
                this.userDataDirectory = LocalPath(userDataDirectory);
                if (IntPtr.Size != 8) throw new InvalidOperationException("The pinned WebView2 bundle requires a 64-bit launcher.");
                if (!InstalledEvergreen()) throw new InvalidOperationException("The Microsoft WebView2 Runtime is unavailable.");
                CheckOverrides();
                foreach (KeyValuePair<string, string> item in expectedHashes)
                {
                    if (!ValidHash(item.Value)) throw new InvalidDataException("A WebView2 dependency hash is missing.");
                    using (FileStream file = File.OpenRead(Path.Combine(this.sdkDirectory, item.Key)))
                        CheckHash(file, item.Value);
                }
                IsAvailable = true; UnavailableReason = String.Empty;
            }
            catch (Exception error)
            {
                IsAvailable = false; UnavailableReason = ShortError(error);
            }
        }

        // UI-thread only. Does not initialize or launch a browser until the user opens this surface.
        public void Show(IWin32Window owner)
        {
            EnsureUi();
            if (disposed) return;
            if (!IsAvailable) { Publish("unavailable", UnavailableReason, null, null, false, false); return; }
            if (form != null && !form.IsDisposed)
            {
                form.Show(); form.Activate(); return;
            }
            Form current = new Form
            {
                Text = "Foxhound - PortWatch",
                StartPosition = FormStartPosition.CenterParent,
                Size = new Size(1080, 800),
                MinimumSize = new Size(760, 560),
                BackColor = Color.FromArgb(18, 23, 35)
            };
            statusLabel = new Label
            {
                Dock = DockStyle.Bottom, Height = 55, Padding = new Padding(12, 8, 12, 8),
                ForeColor = Color.White, BackColor = Color.FromArgb(24, 29, 44),
                Text = "Sign in through PortWatch's own page. Closing this window does not stop your game."
            };
            Button check = new Button { Text = "Check queued nomination", Dock = DockStyle.Top, Height = 32 };
            check.Click += delegate { TryReadinessCheck(); };
            current.Controls.Add(statusLabel); current.Controls.Add(check);
            form = current;
            int generation = ++browserGeneration;
            current.FormClosed += delegate { CloseBrowserLocal(current); };
            current.Shown += async delegate
            {
                try { await InitializeBrowserAsync(current, generation); }
                catch (Exception error)
                {
                    if (disposed || generation != browserGeneration) return;
                    IsAvailable = false; UnavailableReason = ShortError(error);
                    Publish("unavailable", "Embedded connection unavailable: " + UnavailableReason,
                        null, null, false, false);
                }
            };
            current.Show(owner);
        }

        public void SetAutoSubmitEnabled(bool enabled)
        {
            EnsureUi();
            if (disposed) return;
            autoEnabled = enabled;
            if (!enabled && operation != null && !operation.AttemptRecorded)
            {
                PauseChecking();
                Publish("queued", "Automatic nomination is paused; the local draft is retained.",
                    null, null, false, false);
            }
            else if (enabled) TryReadinessCheck();
        }

        // The controller qualifies the exact outbox; the adapter freshly verifies its public repository.
        // No trusted flag is accepted from an arbitrary outbox JSON object.
        public void QueueNomination(PortWatchNominationDraft draft, string outboxPath, bool rootQualified)
        {
            EnsureUi();
            if (disposed) return;
            if (operation != null && operation.AttemptRecorded && operation.Phase == "posting")
                throw new InvalidOperationException("A nomination already has an unresolved response.");
            if (!rootQualified) throw new InvalidOperationException("The controller has not qualified this nomination.");
            if (draft == null) throw new ArgumentNullException("draft");
            string path = LocalPath(outboxPath);
            ValidateDraft(draft, path, true);
            deadlineTimer.Stop();
            operation = new Operation
            {
                Draft = draft, OutboxPath = path, RootQualified = rootQualified, Phase = "waiting",
                ReconcileOnly = File.Exists(path + ".attempt.json") || File.Exists(path + ".result.json"),
                AttemptRecorded = File.Exists(path + ".attempt.json")
            };
            Publish("queued", operation.ReconcileOnly
                ? "An earlier receipt exists. Only a public-list reconciliation is allowed."
                : "Nomination queued. Automatic submission requires your enabled toggle and PortWatch eligibility.",
                null, null, false, false);
            TryReadinessCheck();
        }

        private async Task InitializeBrowserAsync(Form current, int generation)
        {
            {
                LoadPinnedSdk();
                Type viewType = formsAssembly.GetType("Microsoft.Web.WebView2.WinForms.WebView2", true);
                Type propertiesType = formsAssembly.GetType(
                    "Microsoft.Web.WebView2.WinForms.CoreWebView2CreationProperties", true);
                Control browser = (Control)Activator.CreateInstance(viewType);
                object properties = Activator.CreateInstance(propertiesType);
                Set(properties, "UserDataFolder", userDataDirectory);
                Set(browser, "CreationProperties", properties);
                browser.Dock = DockStyle.Fill;
                view = browser;
                current.Controls.Add(browser); browser.BringToFront();
                MethodInfo ensure = viewType.GetMethods().Where(m => m.Name == "EnsureCoreWebView2Async")
                    .OrderBy(m => m.GetParameters().Length).First();
                object[] args = new object[ensure.GetParameters().Length];
                await (Task)ensure.Invoke(browser, args);
                if (disposed || generation != browserGeneration || current != form || current.IsDisposed) return;
                core = Get(browser, "CoreWebView2");
                if (core == null) throw new InvalidOperationException("WebView2 initialization returned no browser.");
                object settings = Get(core, "Settings");
                Set(settings, "AreHostObjectsAllowed", false);
                Set(settings, "IsWebMessageEnabled", true);
                AddHook(core, "NavigationStarting", "OnNavigationStarting");
                AddHook(core, "NavigationCompleted", "OnNavigationCompleted");
                AddHook(core, "WebMessageReceived", "OnWebMessage");
                AddHook(core, "NewWindowRequested", "OnNewWindowRequested");
                AddHook(core, "ProcessFailed", "OnProcessFailed");
                Call(core, "Navigate", LabUrl);
            }
        }

        private void LoadPinnedSdk()
        {
            if (coreAssembly != null) return;
            CheckOverrides();
            if (!InstalledEvergreen()) throw new InvalidOperationException("The WebView2 Runtime is unavailable.");
            foreach (KeyValuePair<string, string> item in expectedHashes)
            {
                FileStream file = new FileStream(Path.Combine(sdkDirectory, item.Key),
                    FileMode.Open, FileAccess.Read, FileShare.Read);
                try { CheckHash(file, item.Value); pins.Add(file); }
                catch { file.Dispose(); throw; }
            }
            lock (SdkGate)
            {
                coreAssembly = Assembly.LoadFrom(Path.Combine(sdkDirectory, "Microsoft.Web.WebView2.Core.dll"));
                formsAssembly = Assembly.LoadFrom(Path.Combine(sdkDirectory, "Microsoft.Web.WebView2.WinForms.dll"));
                CheckAssemblyLocation(coreAssembly, "Microsoft.Web.WebView2.Core.dll");
                CheckAssemblyLocation(formsAssembly, "Microsoft.Web.WebView2.WinForms.dll");
                if (configuredLoaderDirectory != null &&
                    !String.Equals(configuredLoaderDirectory, sdkDirectory, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("Another WebView2 SDK bundle is already active.");
                if (configuredLoaderDirectory == null)
                {
                    Type environment = coreAssembly.GetType("Microsoft.Web.WebView2.Core.CoreWebView2Environment", true);
                    MethodInfo setLoader = environment.GetMethod("SetLoaderDllFolderPath",
                        BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(string) }, null);
                    if (setLoader == null) throw new MissingMethodException("SetLoaderDllFolderPath");
                    setLoader.Invoke(null, new object[] { sdkDirectory });
                    configuredLoaderDirectory = sdkDirectory;
                }
            }
        }

        private void CheckAssemblyLocation(Assembly assembly, string name)
        {
            if (!String.Equals(Path.GetFullPath(assembly.Location), Path.Combine(sdkDirectory, name),
                StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("A different WebView2 managed assembly is already loaded.");
        }

        private void TryReadinessCheck()
        {
            if (disposed || core == null || operation == null || !autoEnabled) return;
            if (operation.Phase == "checking" || operation.Phase == "posting") return;
            if (!IsLabPage(CoreSource()))
            {
                Publish("sign-in-needed", "Open the official PortWatch Lab page and complete its sign-in.",
                    null, null, false, false); return;
            }
            Operation current = operation;
            try { ValidateOperation(current, !current.ReconcileOnly); }
            catch (Exception error)
            {
                Publish("queued", ShortError(error), null, null, true, false); return;
            }
            current.Nonce = Guid.NewGuid().ToString("N");
            current.Phase = "checking";
            current.DeadlineUtc = DateTime.UtcNow.AddSeconds(40);
            deadlineTimer.Start();
            RunScript(current, BuildScript(current, false));
        }

        private async void RunScript(Operation current, string script)
        {
            string nonce = current.Nonce;
            try
            {
                if (disposed || core == null || operation != current || !IsLabPage(CoreSource()))
                    throw new InvalidOperationException("The official Lab page is no longer active.");
                string result = await (Task<string>)Call(core, "ExecuteScriptAsync", script);
                if (disposed || operation != current || current.Nonce != nonce) return;
                if (result != "\"started\"") throw new InvalidOperationException("The Lab bridge did not start.");
            }
            catch (Exception error)
            {
                if (disposed || operation != current || current.Nonce != nonce) return;
                Finish("uncertain", ShortError(error), null, null, current.AttemptRecorded);
            }
        }

        private void OnNavigationStarting(object sender, EventArgs args)
        {
            string uri = Convert.ToString(Get(args, "Uri"), CultureInfo.InvariantCulture);
            if (!AllowedNavigation(uri))
            {
                Set(args, "Cancel", true);
                autoEnabled = false;
                if (operation != null && operation.AttemptRecorded && operation.Phase == "posting")
                    Finish("uncertain", "Navigation interrupted a nomination; it will not be retried.", null, null, true);
                else
                {
                    PauseChecking();
                    Publish("sign-in-needed",
                        "This provider destination is unsupported. Continue through the official browser; no bypass was attempted.",
                        null, null, false, false);
                }
                return;
            }
            if (operation != null && operation.Phase == "posting")
                Finish("uncertain", "The page navigated before a response was confirmed. Check the public list.",
                    null, null, true);
            else PauseChecking();
        }

        private void OnNavigationCompleted(object sender, EventArgs args)
        {
            if (disposed || core == null) return;
            object success = Get(args, "IsSuccess");
            int httpStatus = OptionalInt(args, "HttpStatusCode");
            if (!(success is bool) || !(bool)success || httpStatus >= 400)
            {
                autoEnabled = false; PauseChecking();
                Publish("sign-in-needed",
                    "Embedded navigation or sign-in was refused. Use the official page; no certificate or provider checks were bypassed.",
                    null, httpStatus > 0 ? (int?)httpStatus : null, false, false); return;
            }
            Uri uri;
            if (!Uri.TryCreate(CoreSource(), UriKind.Absolute, out uri) || !IsLabPage(uri.AbsoluteUri)) return;
            if (uri.Fragment.StartsWith("#error=", StringComparison.Ordinal))
            {
                string message = "PortWatch sign-in did not complete.";
                try { message = Clean(Uri.UnescapeDataString(uri.Fragment.Substring(7))); } catch { }
                autoEnabled = false; PauseChecking();
                string state = message.IndexOf("Join the PortWatch Lab", StringComparison.OrdinalIgnoreCase) >= 0
                    ? "not-member" : "sign-in-needed";
                Publish(state, message, null, null, false, false); return;
            }
            TryReadinessCheck();
        }

        private void OnNewWindowRequested(object sender, EventArgs args)
        {
            Set(args, "Handled", true);
            autoEnabled = false; PauseChecking();
            Publish("sign-in-needed",
                "The page requested a separate window. Use the official browser if the provider requires it.",
                null, null, false, false);
        }

        private void OnProcessFailed(object sender, EventArgs args)
        {
            if (operation != null && operation.AttemptRecorded)
                Finish("uncertain", "The embedded browser ended before the response was confirmed.", null, null, true);
            IsAvailable = false; UnavailableReason = "The embedded browser process failed.";
            Publish("unavailable", UnavailableReason, null, null, false, false);
        }

        private void OnWebMessage(object sender, EventArgs args)
        {
            if (disposed || operation == null || core == null) return;
            if (!IsLabPage(Convert.ToString(Get(args, "Source"), CultureInfo.InvariantCulture)) ||
                !IsLabPage(CoreSource())) return;
            string raw = Convert.ToString(Get(args, "WebMessageAsJson"), CultureInfo.InvariantCulture);
            if (String.IsNullOrEmpty(raw) || raw.Length > 8192) return;
            Dictionary<string, object> message;
            try { message = json.DeserializeObject(raw) as Dictionary<string, object>; }
            catch { return; }
            Operation current = operation;
            if (message == null || Text(message, "channel") != "foxhound-nomination-v1" ||
                Text(message, "nonce") != current.Nonce) return;
            string state = Text(message, "state");
            int? http = Number(message, "httpStatus");
            string buildId = Text(message, "buildId");
            if (buildId != null && (buildId.Length > 120 ||
                buildId.Any(c => !Char.IsLetterOrDigit(c) && c != '-' && c != '_'))) return;
            if (state == "ready")
            {
                if (current.Phase != "checking" || current.ReconcileOnly) return;
                try
                {
                    ValidateOperation(current, true);
                    if (!autoEnabled || !IsLabPage(CoreSource()))
                        throw new InvalidOperationException("Automatic submission is no longer enabled on the Lab page.");
                    PortWatchClient.BeginNominationAttempt(current.OutboxPath, current.Draft);
                    current.AttemptRecorded = true;
                    current.Phase = "posting";
                    current.DeadlineUtc = DateTime.UtcNow.AddSeconds(40);
                    Publish("queued", "Submitting this one verified nomination through PortWatch.",
                        null, null, false, false);
                    // A UI callback above may close the window or disable the toggle.
                    if (disposed || operation != current || !autoEnabled || !IsLabPage(CoreSource()))
                    {
                        if (!disposed && operation == current)
                            Finish("uncertain", "Submission stopped after its attempt was recorded; no automatic retry.",
                                null, null, true);
                        return;
                    }
                    RunScript(current, BuildScript(current, true));
                }
                catch (Exception error)
                {
                    Finish(current.AttemptRecorded ? "uncertain" : "rejected",
                        ShortError(error), null, null, current.AttemptRecorded);
                }
                return;
            }
            string[] accepted = { "queued", "sign-in-needed", "not-member", "trusted-level2-needed",
                "already-listed", "submitted", "rejected", "rate-limited", "uncertain" };
            if (!accepted.Contains(state)) return;
            if (state == "submitted" && (current.Phase != "posting" || !current.AttemptRecorded ||
                http != 200 || String.IsNullOrEmpty(buildId))) return;
            bool recheck = Bool(message, "needsRepositoryRecheck");
            string detail = Clean(Text(message, "message"));
            if (state == "already-listed" && String.IsNullOrEmpty(buildId)) return;
            if (!current.AttemptRecorded &&
                (state == "sign-in-needed" || state == "trusted-level2-needed" ||
                 state == "not-member" || state == "queued"))
            {
                PauseChecking();
                Publish(state, detail, buildId, http, recheck, false);
                return;
            }
            Finish(state, detail, buildId, http,
                state == "uncertain" && current.AttemptRecorded, recheck);
        }

        private void Finish(string state, string message, string buildId, int? httpStatus,
            bool uncertain, bool recheck = false)
        {
            Operation current = operation;
            if (current == null) return;
            deadlineTimer.Stop();
            string receiptState = state;
            if (current.AttemptRecorded && state != "submitted" && state != "already-listed" &&
                state != "rate-limited" && state != "uncertain") receiptState = "rejected";
            if (current.AttemptRecorded || state == "already-listed")
            {
                try
                {
                    if (!File.Exists(current.OutboxPath + ".result.json"))
                        PortWatchClient.RecordNominationResult(current.OutboxPath, current.Draft,
                            receiptState, buildId, message, httpStatus);
                }
                catch (Exception error)
                {
                    message = message + " Result receipt could not be written: " + ShortError(error);
                    uncertain = true;
                }
            }
            current.Phase = "finished";
            Publish(state, message, buildId, httpStatus, recheck, uncertain);
            if (operation == current) operation = null;
        }

        private void OnDeadline(object sender, EventArgs args)
        {
            if (operation == null || DateTime.UtcNow < operation.DeadlineUtc) return;
            if (operation.AttemptRecorded)
                Finish("uncertain", "No confirmed response arrived. The attempt is retained and will not be repeated.",
                    null, null, true);
            else
            {
                PauseChecking();
                Publish("queued", "The eligibility check timed out. Use Check queued nomination to try the read again.",
                    null, null, false, false);
            }
        }

        private void PauseChecking()
        {
            if (operation == null || operation.Phase == "posting") return;
            operation.Nonce = null; operation.Phase = "waiting"; deadlineTimer.Stop();
        }

        private void ValidateOperation(Operation current, bool requireFresh)
        {
            if (!current.RootQualified) throw new InvalidOperationException("Controller qualification is missing.");
            ValidateDraft(current.Draft, current.OutboxPath, requireFresh);
        }

        private static void ValidateDraft(PortWatchNominationDraft draft, string path, bool requireFresh)
        {
            PortWatchNominationDraft rebuilt = PortWatchClient.CreateNominationDraft(
                draft.Repository, draft.ExecutableName, draft.Reason);
            if (!String.Equals(rebuilt.Repository, draft.Repository, StringComparison.Ordinal) ||
                !String.Equals(rebuilt.ExecutableName, draft.ExecutableName, StringComparison.Ordinal) ||
                !String.Equals(rebuilt.Reason, draft.Reason, StringComparison.Ordinal))
                throw new InvalidDataException("The nomination fields are not canonical.");
            // Load validates exactly three payload keys and the hash, retaining legitimate JSON formatting.
            PortWatchNominationDraft saved = PortWatchClient.LoadNominationOutbox(path, draft.Repository);
            if (!String.Equals(saved.PayloadSha256, draft.PayloadSha256, StringComparison.Ordinal) ||
                !String.Equals(saved.PayloadJson, draft.PayloadJson, StringComparison.Ordinal))
                throw new InvalidDataException("The queued nomination changed.");
            if (requireFresh && (!draft.IsPublicRepositoryVerified || !draft.PublicRepositoryVerifiedUtc.HasValue ||
                DateTime.UtcNow - draft.PublicRepositoryVerifiedUtc.Value > TimeSpan.FromMinutes(15) ||
                draft.PublicRepositoryVerifiedUtc.Value > DateTime.UtcNow.AddMinutes(1)))
                throw new InvalidOperationException("The public repository needs to be verified again.");
        }

        private string BuildScript(Operation current, bool commit)
        {
            // PayloadJson is rebuilt/compared above, and the adapter serializes exactly repo/exeName/reason.
            string payload = current.Draft.PayloadJson.Replace("\u2028", "\\u2028").Replace("\u2029", "\\u2029");
            string nonce = json.Serialize(current.Nonce);
            long validUntil = current.Draft.PublicRepositoryVerifiedUtc.HasValue
                ? (long)(current.Draft.PublicRepositoryVerifiedUtc.Value.AddMinutes(15) -
                    new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds : 0;
            string prefix = "(function(){'use strict';const nonce=" + nonce + ",p=" + payload +
                ",commit=" + (commit ? "true" : "false") +
                ",reconcile=" + (current.ReconcileOnly ? "true" : "false") +
                ",validUntil=" + validUntil.ToString(CultureInfo.InvariantCulture) + ";";
            return prefix + @"
function here(){return window===window.top&&location.protocol==='https:'&&
 location.hostname==='portwatch-vi.xyz'&&(location.port===''||location.port==='443')&&location.pathname==='/lab/';}
function send(state,message,extra){if(!here())return;window.chrome.webview.postMessage(Object.assign({
 channel:'foxhound-nomination-v1',nonce:nonce,state:state,message:String(message||'').slice(0,500)},extra||{}));}
function gate(){if(!here())throw new Error('The official Lab page changed.');}
function fresh(){return Date.now()<=validUntil;}
async function request(path,body){
 gate();const ac=new AbortController(),timer=setTimeout(function(){ac.abort();},15000);
 try{
  const options={method:body?'POST':'GET',credentials:'same-origin',mode:'same-origin',
   redirect:'error',cache:'no-store',signal:ac.signal,headers:{'Accept':'application/json'}};
  if(body){options.headers['Content-Type']='application/json';options.body=JSON.stringify(body);}
  gate();const response=await fetch(path,options);gate();
  if(!(response.headers.get('content-type')||'').toLowerCase().includes('application/json'))
   throw new Error('PortWatch did not return JSON.');
  const text=await response.text();gate();
  if(text.length>1048576)throw new Error('PortWatch response exceeded the allowed size.');
  return {status:response.status,ok:response.ok,data:JSON.parse(text)};
 }finally{clearTimeout(timer);}
}
function errorState(code,text){
 if(code===429)return 'rate-limited';
 if(code===401)return 'sign-in-needed';
 if(code===403&&/only members|join the portwatch lab/i.test(text))return 'not-member';
 if(code===403&&/trusted tester/i.test(text))return 'trusted-level2-needed';
 return code>=500?'uncertain':'rejected';
}
async function run(){
 let sent=false;
 try{
  gate();
  if(!commit){
   const list=await request('/api/lab/builds');
   if(!list.ok||!list.data||!Array.isArray(list.data.builds)){
    send(errorState(list.status,''),'The public build list could not be checked.',{httpStatus:list.status});return;}
   const found=list.data.builds.find(function(b){return b&&typeof b.repo==='string'&&
    b.repo.toLowerCase()===p.repo.toLowerCase();});
   if(found){send('already-listed','This exact repository is already on PortWatch.',
    {buildId:found.id,httpStatus:list.status});return;}
   if(reconcile){send('uncertain','The earlier attempt is not confirmed by the public list. Review its receipt; no automatic retry.');return;}
   if(!fresh()){send('queued','The public repository needs to be verified again.',{needsRepositoryRecheck:true});return;}
   const me=await request('/api/lab/me');
   if(!me.ok){send(errorState(me.status,''),'PortWatch eligibility could not be checked.',{httpStatus:me.status});return;}
   if(!me.data||me.data.signedIn!==true){send('sign-in-needed','Complete the official Fluxer sign-in on this page.');return;}
   if(!Object.prototype.hasOwnProperty.call(me.data,'banned')){
    send('rejected','PortWatch returned an unsupported eligibility schema.');return;}
   if(me.data.banned!==null){send('rejected','This account is not permitted to nominate on PortWatch.');return;}
   const level=me.data.user&&me.data.user.level&&me.data.user.level.level;
   if(typeof level!=='number'||!Number.isFinite(level)||level<2){
    send('trusted-level2-needed','PortWatch requires Trusted Tester level 2 to nominate.');return;}
   gate();if(!fresh()){send('queued','The public repository needs to be verified again.',{needsRepositoryRecheck:true});return;}
   send('ready','Eligibility checked.');return;
  }
  gate();
  if(!fresh()){send('rejected','The public repository verification expired before submission.',
   {needsRepositoryRecheck:true});return;}
  // No input can choose the endpoint, method, credentials, or body keys.
  const body={repo:p.repo,exeName:p.exeName,reason:p.reason};
  gate();sent=true;const result=await request('/api/lab/nominate',body);
  if(result.ok&&result.data&&result.data.ok===true&&typeof result.data.id==='string'&&
     (result.data.status==='nominated'||result.data.status==='testing')){
   send('submitted','PortWatch accepted the nomination.',{httpStatus:result.status,buildId:result.data.id});return;}
  const detail=result.data&&typeof result.data.error==='string'?result.data.error:'PortWatch refused the nomination.';
  send(errorState(result.status,detail),detail,{httpStatus:result.status});
 }catch(error){
  send(sent?'uncertain':'queued',sent?'The response is unknown. The recorded attempt will not be repeated.':
   'The PortWatch eligibility check did not complete. Check the page and try the read again.');
 }
}
if(!here())return 'wrong-origin';
run();return 'started';
})();";
        }

        private void CloseBrowserLocal(Form closed)
        {
            if (form != closed) return;
            ++browserGeneration;
            deadlineTimer.Stop();
            // The durable attempt remains uncertain until an independently observed result.
            if (!disposed && operation != null)
                Publish(operation.AttemptRecorded ? "uncertain" : "queued",
                    operation.AttemptRecorded
                        ? "The connection window closed. Its attempted nomination will not be repeated automatically."
                        : "The connection window closed; the local draft remains queued.",
                    null, null, false, operation.AttemptRecorded);
            operation = null;
            RemoveHooks(); core = null; view = null; statusLabel = null; form = null;
        }

        public void Dispose()
        {
            EnsureUi();
            if (disposed) return;
            disposed = true; autoEnabled = false; operation = null;
            ++browserGeneration; deadlineTimer.Stop(); deadlineTimer.Dispose();
            RemoveHooks(); core = null;
            Form current = form; form = null; statusLabel = null; view = null;
            if (current != null && !current.IsDisposed) { current.Close(); current.Dispose(); }
            foreach (FileStream pin in pins) pin.Dispose();
            pins.Clear();
            // No controller request, process wait, process termination, UDF deletion, or receipt deletion.
        }

        private void Publish(string state, string message, string buildId, int? httpStatus,
            bool recheck, bool uncertain)
        {
            if (disposed) return;
            string clean = Clean(message);
            if (statusLabel != null && !statusLabel.IsDisposed) statusLabel.Text = clean;
            Operation current = operation;
            PortWatchBridgeStatusEventArgs status = new PortWatchBridgeStatusEventArgs(state, clean,
                buildId, current == null ? null : current.Draft.PayloadSha256, httpStatus, recheck,
                current != null && current.AttemptRecorded, uncertain);
            EventHandler<PortWatchBridgeStatusEventArgs> handler = StatusChanged;
            if (handler != null) handler(this, status);
        }

        private string CoreSource()
        {
            return core == null ? null : Convert.ToString(Get(core, "Source"), CultureInfo.InvariantCulture);
        }

        internal static bool IsLabPage(string text)
        {
            Uri uri;
            return Uri.TryCreate(text, UriKind.Absolute, out uri) && SafeHttps(uri) &&
                String.Equals(uri.Host, "portwatch-vi.xyz", StringComparison.OrdinalIgnoreCase) &&
                uri.AbsolutePath == "/lab/";
        }

        private static bool AllowedNavigation(string text)
        {
            Uri uri;
            if (!Uri.TryCreate(text, UriKind.Absolute, out uri) || !SafeHttps(uri)) return false;
            return String.Equals(uri.Host, "portwatch-vi.xyz", StringComparison.OrdinalIgnoreCase) ||
                String.Equals(uri.Host, "fluxer.com", StringComparison.OrdinalIgnoreCase);
        }

        private static bool SafeHttps(Uri uri)
        {
            return uri.Scheme == Uri.UriSchemeHttps && uri.Port == 443 && String.IsNullOrEmpty(uri.UserInfo);
        }

        private void EnsureUi()
        {
            if (Thread.CurrentThread.ManagedThreadId != uiThread ||
                Thread.CurrentThread.GetApartmentState() != ApartmentState.STA)
                throw new InvalidOperationException("The PortWatch browser bridge must run on the launcher's STA UI thread.");
        }

        private static string LocalPath(string value)
        {
            if (String.IsNullOrWhiteSpace(value) || !Path.IsPathRooted(value) ||
                value.StartsWith(@"\\", StringComparison.Ordinal))
                throw new ArgumentException("An explicit local path is required.");
            return Path.GetFullPath(value);
        }

        private static bool InstalledEvergreen()
        {
            foreach (RegistryHive hive in new[] { RegistryHive.LocalMachine, RegistryHive.CurrentUser })
            {
                using (RegistryKey root = RegistryKey.OpenBaseKey(hive, RegistryView.Registry32))
                using (RegistryKey key = root.OpenSubKey(RuntimeKey, false))
                {
                    Version version;
                    if (key != null && Version.TryParse(key.GetValue("pv") as string, out version) &&
                        version > new Version(0, 0, 0, 0)) return true;
                }
            }
            return false;
        }

        private static void CheckOverrides()
        {
            foreach (string key in new[] { "WEBVIEW2_BROWSER_EXECUTABLE_FOLDER",
                "WEBVIEW2_USER_DATA_FOLDER", "WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS",
                "WEBVIEW2_PIPE_FOR_SCRIPT_DEBUGGER", "WEBVIEW2_RELEASE_CHANNELS",
                "WEBVIEW2_RELEASE_CHANNEL_PREFERENCE" })
                if (!String.IsNullOrEmpty(Environment.GetEnvironmentVariable(key)))
                    throw new InvalidOperationException("A WebView2 environment override prevents an isolated connection.");
        }

        private static bool ValidHash(string value)
        {
            return value != null && value.Length == 64 &&
                value.All(c => (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F'));
        }

        private static void CheckHash(Stream stream, string expected)
        {
            using (SHA256 sha = SHA256.Create())
            {
                string actual = BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", String.Empty);
                if (!String.Equals(actual, expected, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("A WebView2 SDK file does not match its verified hash.");
            }
            stream.Position = 0;
        }

        private void AddHook(object target, string eventName, string methodName)
        {
            EventInfo info = target.GetType().GetEvent(eventName);
            if (info == null) throw new MissingMemberException(eventName);
            MethodInfo method = GetType().GetMethod(methodName, BindingFlags.NonPublic | BindingFlags.Instance);
            ParameterInfo[] signature = info.EventHandlerType.GetMethod("Invoke").GetParameters();
            ParameterExpression first = Expression.Parameter(signature[0].ParameterType, "sender");
            ParameterExpression second = Expression.Parameter(signature[1].ParameterType, "args");
            Delegate handler = Expression.Lambda(info.EventHandlerType,
                Expression.Call(Expression.Constant(this), method,
                    Expression.Convert(first, typeof(object)), Expression.Convert(second, typeof(EventArgs))),
                first, second).Compile();
            info.AddEventHandler(target, handler);
            hooks.Add(new EventHook { Target = target, Event = info, Handler = handler });
        }

        private void RemoveHooks()
        {
            foreach (EventHook hook in hooks)
                try { hook.Event.RemoveEventHandler(hook.Target, hook.Handler); } catch { }
            hooks.Clear();
        }

        private static object Get(object value, string name)
        {
            return value.GetType().GetProperty(name).GetValue(value, null);
        }

        private static void Set(object value, string name, object content)
        {
            value.GetType().GetProperty(name).SetValue(value, content, null);
        }

        private static object Call(object value, string name, params object[] args)
        {
            MethodInfo method = value.GetType().GetMethods().First(m => m.Name == name &&
                m.GetParameters().Length == args.Length);
            return method.Invoke(value, args);
        }

        private static int OptionalInt(object value, string name)
        {
            PropertyInfo property = value.GetType().GetProperty(name);
            return property == null ? 0 : Convert.ToInt32(property.GetValue(value, null), CultureInfo.InvariantCulture);
        }

        private static string Text(Dictionary<string, object> values, string key)
        {
            object value;
            return values.TryGetValue(key, out value) ? value as string : null;
        }

        private static bool Bool(Dictionary<string, object> values, string key)
        {
            object value;
            return values.TryGetValue(key, out value) && value is bool && (bool)value;
        }

        private static int? Number(Dictionary<string, object> values, string key)
        {
            object value;
            if (!values.TryGetValue(key, out value) || value == null) return null;
            if (!(value is int)) return null;
            int result = (int)value;
            return result >= 100 && result <= 599 ? (int?)result : null;
        }

        private static string Clean(string value)
        {
            string text = value ?? String.Empty;
            return new String(text.Where(c => !Char.IsControl(c) || c == ' ').Take(500).ToArray());
        }

        private static string ShortError(Exception error)
        {
            while (error is TargetInvocationException && error.InnerException != null) error = error.InnerException;
            return Clean(error.Message);
        }
    }
}
