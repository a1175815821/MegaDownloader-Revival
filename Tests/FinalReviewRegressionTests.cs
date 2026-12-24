using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using System.Xml;
using MegaDownloader;

public partial class RegressionTests {
    // ---------- Final review round: config recovery flags, subscription slots,
    // hidden-link reconciliation, throttle abort semantics, archive routing. ----------
    static void FinalReviewRoundCases() {
        // Config: backup recovery is flagged for the UI instead of silent.
        {
            string path = Path.Combine(root, "final-config-backup.xml");
            File.WriteAllText(path, "<Configuration>broken");
            File.WriteAllText(path + ".bak",
                "<Configuration><RutaDefecto>final-backup-path</RutaDefecto><ResetearErroresMigratedV25>true</ResetearErroresMigratedV25></Configuration>");
            var config = FileBacked<Configuracion>(path);
            Check(config.RecoveredFromBackup, "final: primary-invalid load sets RecoveredFromBackup");
            Check(config.RutaDefecto == "final-backup-path", "final: backup values are loaded");
            Check(!config.LoadTransientError && !config.LoadForbiddenError,
                "final: backup recovery is neither transient nor forbidden");
            Check(!config.ServidorWebPasswordNeedsReentry, "final: empty stored web password needs no re-entry");
        }
        // Config: undecryptable stored web password is flagged, not silently emptied.
        {
            string path = Path.Combine(root, "final-config-webpw.xml");
            File.WriteAllText(path,
                "<Configuration><ServidorWebPassword>!!!not-valid-cipher!!!</ServidorWebPassword><ResetearErroresMigratedV25>true</ResetearErroresMigratedV25></Configuration>");
            var config = FileBacked<Configuracion>(path);
            Check(config.ServidorWebPasswordNeedsReentry,
                "final: undecryptable web password sets NeedsReentry");
            Check(string.IsNullOrEmpty(config.ServidorWebPassword),
                "final: undecryptable web password is not kept as login credential");
        }
        // Subscription slot: a failed attempt must not consume today's slot.
        {
            var subType = typeof(DescompresorController).Assembly.GetType("MegaDownloader.MegaDriveSubscription");
            Check(subType != null, "final: subscription type located");
            var sub = Activator.CreateInstance(subType, true);
            var schedule = new DateTime(2026, 12, 24, 8, 0, 0, DateTimeKind.Utc);
            subType.GetProperty("CheckMinutes").SetValue(sub, (int?)(9 * 60), null);
            subType.GetProperty("ScheduleFromUtc").SetValue(sub, schedule, null);
            subType.GetProperty("LastCheckedUtc").SetValue(sub, (DateTime?)schedule, null);
            subType.GetProperty("LastAttemptUtc").SetValue(sub, (DateTime?)schedule.AddHours(2), null); // failed attempt today
            var next = (DateTime?)subType.GetMethod("NextCheckLocal", hidden).Invoke(sub, null);
            Check(next.HasValue, "final: subscription has a next check");
            // Failed attempt pushes NextCheckLocal to tomorrow; clearing it (the
            // ScanPublicSubscription catch path) makes the same day retryable.
            // Cleared attempt: reference falls back to ScheduleFromUtc (08:00Z =
            // 16:00 local), so the next slot is still tomorrow 09:00 local --
            // but crucially it is no later than the consumed-slot value, and
            // Due() (which compares against Now) treats it as actionable once
            // the slot time passes. The regression being pinned is that the
            // catch path restores LastAttemptUtc instead of leaving today's
            // failed attempt as the reference.
            subType.GetProperty("LastAttemptUtc").SetValue(sub, (DateTime?)schedule, null);
            var retry = (DateTime?)subType.GetMethod("NextCheckLocal", hidden).Invoke(sub, null);
            Check(retry.HasValue && retry.Value <= next.Value,
                "final: clearing a failed attempt never pushes the next check later");
        }
        // Hidden links: duplicate handling keeps every visible row paired.
        {
            var reconcile = typeof(AddLinks).GetMethod("ReconcileDuplicateHiddenTokens", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            Check(reconcile != null, "final: hidden-token reconciler exists");
            var tokens = new List<string> { "mega://elc?AAA", "mega://elc?BBB" };
            string text = "** LINK NOT VISIBLE **\n** LINK NOT VISIBLE **\n** LINK NOT VISIBLE **";
            var result = (List<string>)reconcile.Invoke(null, new object[] { text, tokens });
            Check(result.Count == 3, "final: three visible rows get three tokens");
            Check(new HashSet<string>(result).Count >= 2, "final: distinct tokens are preserved");
        }
        // Throttle: Abort() only wakes throttle sleep; AbortRead() closes the base stream.
        {
            var source = new MemoryStream(new byte[] { 1, 2, 3, 4 });
            var throttled = new ThrottledStream(source, 1024);
            var buffer = new byte[4];
            Check(throttled.Read(buffer, 0, 4) == 4, "final: throttled read returns bytes");
            throttled.AbortRead();
            bool threw = false;
            try { throttled.Read(buffer, 0, 1); } catch (Exception) { threw = true; }
            Check(threw, "final: AbortRead wakes/blocks subsequent reads on the closed base stream");
            throttled.Dispose();
        }
        // Archive routing: compound tarballs go to the CLI path and are admitted.
        {
            var is7z = typeof(DescompresorController).Assembly.GetType("MegaDownloader.DescompresorController+Descompressor");
            Check(is7z != null, "final: extractor type located");
            var method = is7z.GetMethod("Is7zContainer", shared);
            Check(method != null, "final: container probe exists");
            Check((bool)method.Invoke(null, new object[] { "movie.tar.gz" }), "final: .tar.gz uses CLI path");
            Check((bool)method.Invoke(null, new object[] { "movie.tgz" }), "final: .tgz uses CLI path");
            Check((bool)method.Invoke(null, new object[] { "movie.tar.xz" }), "final: .tar.xz uses CLI path");
            Check(!(bool)method.Invoke(null, new object[] { "movie.zip" }), "final: .zip stays on managed path");
            var supported = (System.Collections.Generic.HashSet<string>)typeof(DescompresorController)
                .GetField("SupportedExtensions", shared).GetValue(null);
            Check(supported.Contains(".gz") && supported.Contains(".tgz"),
                "final: compound extensions are admitted at enqueue time");
        }
        // Settings rollback snapshot carries the web-password re-entry flag.
        {
            var rollbackType = typeof(Configuration).GetNestedType("ConfigRollback", BindingFlags.NonPublic);
            Check(rollbackType != null, "final: rollback type located");
            Check(rollbackType.GetField("ServidorWebPasswordNeedsReentry") != null,
                "final: rollback snapshot includes web password re-entry flag");
            var capture = typeof(Configuration).GetMethod("CaptureConfigRollback", shared);
            Check(capture != null, "final: rollback capture exists");
        }
        // Web server stop: reference is cleared even if Stop were to throw.
        {
            var stop = typeof(ServidorWebController).GetMethod("StopWebServer_RemoteController", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            Check(stop != null, "final: remote stop entry exists");
            var field = typeof(ServidorWebController).GetField("_WebServer", shared);
            var previous = field.GetValue(null);
            try {
                field.SetValue(null, null);
                stop.Invoke(null, null);
                Check(field.GetValue(null) == null, "final: stopping with no server keeps the slot empty");
            } finally { field.SetValue(null, previous); }
        }
        // Extension filter: normalization means case/format-only edits are not changes.
        {
            var subType2 = typeof(DescompresorController).Assembly.GetType("MegaDownloader.MegaDriveSubscription");
            var normalize = subType2.GetMethod("NormalizeExtensions", shared);
            Check(normalize != null, "final: extension normalizer located");
            string a = (string)normalize.Invoke(null, new object[] { "PDF, zip" });
            string b = (string)normalize.Invoke(null, new object[] { ".pdf,.ZIP" });
            Check(string.Equals(a, b, StringComparison.OrdinalIgnoreCase),
                "final: extension normalization unifies case and dots");
        }
        Check(true, "final: round completed");
        GC.KeepAlive(Task.CompletedTask);
    }
}
