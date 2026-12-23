using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using ULTRAKILL.Bloodlink.Replays;
using ULTRAKILL.Bloodlink.UI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ULTRAKILL.Bloodlink.Core
{
    // The REPLAYS page. The folder is read on a worker thread and a cover is only
    // decoded once its row is on screen: a long history used to freeze the menu.
    public sealed partial class BloodlinkPlugin
    {
        private sealed class ReplayEntry
        {
            public string Directory, Title, Detail;
            public List<string> Directories;
            public int Format;
            public long Bytes;
        }
        private sealed class ReplayRow
        {
            public ReplayEntry Entry; public RectTransform Rect; public RawImage Cover; public bool Requested;
        }
        private const float ReplayRowHeight = 136f, ReplayRowStep = 148f, ReplayListHeight = 310f;
        private readonly Dictionary<string, Texture2D> replayCovers = new Dictionary<string, Texture2D>(StringComparer.OrdinalIgnoreCase);
        private readonly List<ReplayRow> replayRows = new List<ReplayRow>();
        private RectTransform replayRowsRoot;
        private Task<List<ReplayEntry>> replayLibraryTask;
        private List<ReplayEntry> replayLibrary;
        private Task<byte[]> replayCoverTask;
        private ReplayRow replayCoverRow;

        private void BuildTerminalReplays()
        {
            EnsureReplayConfiguration();
            var card = TerminalCard(terminalPage.transform, "R E P L A Y S", 20, 58, 1140, 470);
            var record = TerminalButton(card, "RECORD NEXT MATCH", 16, 48, 330, 42, () =>
            {
                replayRecordingEnabled.Value = !replayRecordingEnabled.Value;
                if (!replayRecordingEnabled.Value) StopReplayRecording();
                else { replayRecordingFault = false; replayFaultScene = null; replayError = ""; }
                terminalNextRefresh = 0f;
            });
            TerminalButton(card, "REFRESH", 366, 48, 180, 42, () => { replayLibrary = null; ScanReplayLibrary(); ShowReplayRows(); });
            var detail = TerminalButton(card, "EFFECTS: STANDARD", 566, 48, 360, 42, () => { if (replayWriter == null) replayDetailedCapture.Value = !replayDetailedCapture.Value; terminalNextRefresh = 0f; });
            var notice = TerminalLabel(card, "", 16, 98, 1100, 36, 16);
            replayRowsRoot = terminalScroll = TerminalScroll(card, 12, 140, 1110, ReplayListHeight, ReplayListHeight);
            BindTerminal(() =>
            {
                SetTerminalButtonText(record, replayRecordingEnabled.Value ? "STOP RECORDING" : "RECORD NEXT MATCH");
                SetTerminalButtonText(detail, replayDetailedCapture.Value ? "EFFECTS: FULL" : "EFFECTS: STANDARD");
                detail.interactable = replayWriter == null;
                var problem = !string.IsNullOrEmpty(replayError);
                NativeMenuKit.SetCaption(notice, problem ? replayError : "F8: RECORD REPLAY  //  F6: FREE CAMERA  //  " + (replayWriter != null ? "RECORDING THIS LEVEL" : replayLibrary == null ? "READING RECORDINGS..." :
                    replayLibrary.Count + " RECORDINGS  //  " + ReplaySize(replayLibrary.Sum(entry => entry.Bytes))));
                notice.color = problem ? NativeMenuKit.Red : Color.white;
            });
            ScanReplayLibrary();
            ShowReplayRows();
        }

        private void ScanReplayLibrary()
        {
            if (replayLibraryTask != null) return;
            var folder = ReplayFolder;
            replayLibraryTask = Task.Run(() => ReadReplayLibrary(folder));
        }

        // Worker thread: only files and plain objects.
        private static List<ReplayEntry> ReadReplayLibrary(string folder)
        {
            var sessions = new Dictionary<string, List<KeyValuePair<string, ReplayInfo>>>(StringComparer.Ordinal);
            if (!Directory.Exists(folder)) return new List<ReplayEntry>();
            foreach (var directory in Directory.GetDirectories(folder).OrderBy(path => path, StringComparer.Ordinal))
            {
                try
                {
                    var info = ReplayJson.FromJson<ReplayInfo>(File.ReadAllText(Path.Combine(directory, "info.json")));
                    if (info == null || info.format >= 8 && !File.Exists(Path.Combine(directory, "frames.blr.ready")) || !IsReplayCampaignScene(info.scene) ||
                        !ReplayRecordingProbe.HasPlayers(Path.Combine(directory, "frames.blr"), info.format)) continue;
                    var key = string.IsNullOrEmpty(info.session) ? directory : info.session;
                    if (!sessions.TryGetValue(key, out var parts)) sessions.Add(key, parts = new List<KeyValuePair<string, ReplayInfo>>());
                    parts.Add(new KeyValuePair<string, ReplayInfo>(directory, info));
                }
                // One unreadable recording must not hide the others.
                catch (Exception) { }
            }
            var result = new List<ReplayEntry>();
            foreach (var parts in sessions.Values)
            {
                var first = parts[0].Value;
                var levels = parts.Select(part => part.Value.level ?? part.Value.scene ?? "?").Where((level, index) => index == 0 || level != (parts[index - 1].Value.level ?? parts[index - 1].Value.scene ?? "?")).ToArray();
                var players = parts.SelectMany(part => part.Value.players ?? Array.Empty<string>()).Where(name => !string.IsNullOrEmpty(name)).Distinct().ToArray();
                float seconds = parts.Sum(part => float.IsNaN(part.Value.duration) || float.IsInfinity(part.Value.duration) ? 0f : Mathf.Max(0f, part.Value.duration));
                var when = DateTime.TryParse(first.date, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind, out var stamp) ? stamp.ToLocalTime().ToString("yyyy-MM-dd  HH:mm") : first.date ?? "";
                long bytes = 0;
                foreach (var part in parts)
                    try { bytes += new DirectoryInfo(part.Key).GetFiles().Sum(file => file.Length); } catch (IOException) { }
                result.Add(new ReplayEntry
                {
                    Directory = parts[0].Key, Directories = parts.Select(part => part.Key).ToList(), Format = parts.Min(part => part.Value.format), Bytes = bytes,
                    Title = string.Join("  >  ", levels).ToUpperInvariant(),
                    Detail = string.Join(", ", players).ToUpperInvariant() + "\n" + when + "  //  " + ReplayLength(seconds) + "  //  " + ReplaySize(bytes)
                });
            }
            return result.OrderByDescending(entry => entry.Directory, StringComparer.Ordinal).ToList();
        }
        private static string ReplayLength(float seconds) => TimeSpan.FromSeconds(seconds).ToString(seconds >= 3600f ? @"h\:mm\:ss" : @"mm\:ss");
        private static string ReplaySize(long bytes) => bytes >= 1L << 30 ? (bytes / (float)(1L << 30)).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " GB" :
            Mathf.Max(1, Mathf.RoundToInt(bytes / (float)(1L << 20))) + " MB";

        private void ShowReplayRows()
        {
            if (replayRowsRoot == null) return;
            foreach (var row in replayRows) if (row.Rect != null) { row.Rect.gameObject.SetActive(false); Destroy(row.Rect.gameObject); }
            replayRows.Clear();
            var count = replayLibrary != null ? replayLibrary.Count : 0;
            replayRowsRoot.sizeDelta = new Vector2(replayRowsRoot.sizeDelta.x, Mathf.Max(ReplayListHeight, count * ReplayRowStep));
            if (count == 0)
            {
                var text = TerminalLabel(replayRowsRoot, replayLibrary == null ? "READING RECORDINGS..." : "NO RECORDINGS YET. TURN RECORDING ON AND PLAY A CO-OP MATCH.", 20, 20, 1000, 50, 22);
                replayRows.Add(new ReplayRow { Rect = text.rectTransform }); return;
            }
            for (int i = 0; i < count; i++)
            {
                var entry = replayLibrary[i];
                var button = TerminalButton(replayRowsRoot, "", 0, i * ReplayRowStep, 1080, ReplayRowHeight, () => { OpenReplay(entry.Directory); terminalNextRefresh = 0f; });
                button.interactable = !network.IsRunning;
                var row = new ReplayRow { Entry = entry, Rect = (RectTransform)button.transform };
                row.Cover = TerminalRect("Cover", button.transform, 8, 8, 208, 117).gameObject.AddComponent<RawImage>();
                row.Cover.raycastTarget = false; row.Cover.color = Color.clear;
                if (replayCovers.TryGetValue(entry.Directory, out var cover) && cover != null) { row.Cover.texture = cover; row.Cover.color = Color.white; row.Requested = true; }
                TerminalLabel(button.transform, entry.Title, 234, 10, 780, 34, 26, false);
                TerminalLabel(button.transform, entry.Detail, 234, 48, 780, 52, 17, false).color = new Color(.78f, .78f, .8f, 1f);
                var quality = TerminalLabel(button.transform, entry.Format >= ReplayFormat.Current ? "FULL REPLAY" : entry.Format >= ReplayFormat.Binary ? "REDUCED EFFECTS" : entry.Format >= 9 ? "WORLD ONLY" : "OLD FORMAT  //  PARTIAL", 234, 102, 780, 24, 14);
                quality.color = entry.Format >= 9 ? new Color(.9f, .12f, .16f, 1f) : new Color(.6f, .6f, .6f, 1f); quality.characterSpacing = 3f;
                var remove = TerminalButton(button.transform, "X", 1034, 12, 34, 34, () => ConfirmReplayDelete(entry));
                NativeMenuKit.CaptionOf(remove).margin = Vector4.zero;
                remove.interactable = !entry.Directories.Contains(replayDirectory) || replayWriter == null;
                replayRows.Add(row);
            }
        }

        private void PumpReplayLibrary()
        {
            if (replayLibraryTask != null && replayLibraryTask.IsCompleted)
            {
                var finished = replayLibraryTask; replayLibraryTask = null;
                if (finished.IsFaulted) { Logger.LogWarning("Replay library: " + finished.Exception.GetBaseException().Message); replayLibrary = new List<ReplayEntry>(); }
                else replayLibrary = finished.Result;
                ShowReplayRows(); terminalNextRefresh = 0f;
            }
            if (replayCoverTask != null)
            {
                if (!replayCoverTask.IsCompleted) return;
                var bytes = replayCoverTask.IsFaulted ? null : replayCoverTask.Result; var target = replayCoverRow;
                replayCoverTask = null; replayCoverRow = null;
                if (bytes == null || target == null) return;
                var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
                if (!texture.LoadImage(bytes, true)) { Destroy(texture); return; }
                if (replayCovers.TryGetValue(target.Entry.Directory, out var old) && old != null) Destroy(old);
                replayCovers[target.Entry.Directory] = texture;
                if (target.Cover != null) { target.Cover.texture = texture; target.Cover.color = Color.white; }
                return;
            }
            if (replayRowsRoot == null) return;
            float top = replayRowsRoot.anchoredPosition.y - ReplayRowStep, bottom = top + ReplayListHeight + ReplayRowStep * 2f;
            foreach (var row in replayRows)
            {
                if (row.Requested || row.Entry == null || row.Rect == null) continue;
                float y = -row.Rect.anchoredPosition.y;
                if (y < top || y > bottom) continue;
                row.Requested = true; replayCoverRow = row;
                var path = Path.Combine(row.Entry.Directory, "cover.png");
                replayCoverTask = Task.Run(() => File.Exists(path) ? File.ReadAllBytes(path) : null);
                return;
            }
        }

        private void ConfirmReplayDelete(ReplayEntry entry)
        {
            var modal = OpenTerminalModal("DELETE THIS RECORDING?", 260);
            TerminalLabel(modal, entry.Title + "\n" + entry.Detail, 24, 62, 472, 96, 16, false);
            TerminalButton(modal, "CANCEL", 268, 172, 228, 46, CloseTerminalModal);
            TerminalButton(modal, "DELETE", 24, 172, 228, 46, () =>
            {
                var folder = Path.GetFullPath(ReplayFolder).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
                try
                {
                    foreach (var directory in entry.Directories)
                    {
                        var full = Path.GetFullPath(directory);
                        // Only a recording folder directly inside the library, never the one being written.
                        if (!full.StartsWith(folder, StringComparison.OrdinalIgnoreCase) || full.IndexOf(Path.DirectorySeparatorChar, folder.Length) >= 0 ||
                            replayWriter != null && string.Equals(full, Path.GetFullPath(replayDirectory), StringComparison.OrdinalIgnoreCase)) continue;
                        if (Directory.Exists(full)) Directory.Delete(full, true);
                    }
                }
                catch (Exception error) { TerminalModalError(error.Message); return; }
                if (replayCovers.TryGetValue(entry.Directory, out var cover)) { if (cover != null) Destroy(cover); replayCovers.Remove(entry.Directory); }
                CloseTerminalModal();
                replayLibrary?.Remove(entry); ShowReplayRows(); terminalNextRefresh = 0f;
            });
        }

        private void ReleaseReplayCovers()
        {
            foreach (var texture in replayCovers.Values) if (texture != null) Destroy(texture);
            replayCovers.Clear();
        }
    }
}
