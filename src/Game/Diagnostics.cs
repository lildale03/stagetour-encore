using System;
using System.Collections.Generic;
using System.Text;
using RebirthCommon.Info;
using RebirthCommon.Parsing;
using RebirthCommon.Song;

namespace Encore.Game
{
    /// Logs the exact contents of an official chart and song entry. Comparing this with
    /// what the loader builds is how the remaining format assumptions get confirmed.
    public static unsafe class Diagnostics
    {
        private static bool _entryDone;
        private static readonly HashSet<string> _charts = new HashSet<string>();

        public static string FirstOfficialId;
        private static bool _officialChartDone;

        /// Loads one official chart through the game's own code path and logs its layout.
        public static void DumpOfficialChartOnce()
        {
            if (_officialChartDone || FirstOfficialId == null) return;
            _officialChartDone = true;
            try
            {
                var node = RebirthClient.Common.GlobalVariables.Songs.GetSongNode(FirstOfficialId);
                if (node == null) { Plugin.Log.LogWarning("[diag] official node not found"); return; }
                var chart = node.LoadChart(new Il2CppSystem.Threading.CancellationToken());
                if (chart == null) { Plugin.Log.LogWarning("[diag] official chart was null"); return; }
                DumpChart(chart, FirstOfficialId);
                chart.Dispose();
            }
            catch (Exception ex) { Plugin.Log.LogWarning($"[diag] official chart dump failed: {ex.Message}"); }
        }

        public static void DumpEntry(SongEntry e)
        {
            if (_entryDone) return;
            _entryDone = true;
            FirstOfficialId = e.Id;
            try
            {
                var sb = new StringBuilder();
                sb.AppendLine($"[diag] Official entry {e.Id}");
                var s = e.Settings;
                sb.AppendLine($"[diag]  Settings: HopoThreshold={s.HopoThreshold} SustainCutoff={s.SustainCutoff} SustainGap={s.SustainGap}");
                sb.AppendLine($"[diag]  SongLength={e.Song.SongLength} PreviewStart={e.Chart.PreviewStart}");
                var bpms = e.Song.BPM;
                if (bpms != null) { var l = new List<string>(); foreach (var b in bpms) l.Add(b.ToString("F1")); sb.AppendLine($"[diag]  BPM=[{string.Join(", ", l)}]"); }
                var d = e.Difficulties;
                sb.AppendLine($"[diag]  Band={d.Band}");
                foreach (var inst in new[] { Instrument.FiveFretGuitar, Instrument.FiveFretRhythm, Instrument.FourLaneDrums, Instrument.ProDrums, Instrument.Vocals })
                {
                    byte ib = (byte)inst;
                    // Boxing a Nullable<double> yields null or a boxed double.
                    var boxed = Raw.Call(e.Pointer, "get_Item", (IntPtr)(&ib));
                    string v = boxed == IntPtr.Zero ? "null" : (*(double*)Il2CppInterop.Runtime.IL2CPP.il2cpp_object_unbox(boxed)).ToString("F3");
                    sb.AppendLine($"[diag]  entry[{inst}] = {v}");
                }
                var lg = d.LeadGuitar;
                if (lg != null && lg.Expert != null && lg.Expert.HasValue)
                {
                    var r = lg.Expert.Value;
                    sb.AppendLine($"[diag]  LeadGuitar.Expert: Rating={r.Rating} Density={r.Density} Peak={r.Peak} Strum={r.Strumming} Tap={r.Tapping} Chord={r.Chording}");
                }
                var dr = d.Drums;
                if (dr != null && dr.Expert != null && dr.Expert.HasValue)
                {
                    var r = dr.Expert.Value;
                    sb.AppendLine($"[diag]  Drums.Expert: Rating={r.Rating} Density={r.Density} Peak={r.Peak}");
                }
                Plugin.Log.LogInfo(sb.ToString());
            }
            catch (Exception ex) { Plugin.Log.LogWarning($"[diag] entry dump failed: {ex.Message}"); }
        }

        public static void DumpChart(Chart chart, string id)
        {
            if (_charts.Count >= 2 || !_charts.Add(id)) return;
            var sb = new StringBuilder();
            try
            {
                IntPtr c = chart.Pointer;
                sb.AppendLine($"[diag] Official chart {id}");
                sb.AppendLine($"[diag]  endTime={Raw.GetValue<long>(c, "_endTime")} noteEndTime={Raw.GetValue<long>(c, "_noteEndTime")}");

                var sync = Raw.GetRef(c, "<SyncTrack>k__BackingField");
                sb.AppendLine($"[diag]  resolution={Raw.CallValue<long>(sync, "get_Resolution")}");
                DumpList(sb, "tempo", Raw.GetRef(sync, "<TempoMarkers>k__BackingField"), 4);
                DumpList(sb, "timesig", Raw.GetRef(sync, "<TimeSigs>k__BackingField"), 4);

                var beats = Raw.GetRef(c, "<BeatMap>k__BackingField");
                if (beats != IntPtr.Zero)
                {
                    sb.AppendLine($"[diag]  beats count={Raw.CallValue<int>(beats, "get_Count")}");
                    DumpList(sb, "beats.all", Raw.Call(beats, "get_AllBeats"), 8);
                }

                foreach (var (label, field) in new[] { ("guitar", "<FiveFretGuitar>k__BackingField"), ("rhythm", "<FiveFretRhythm>k__BackingField") })
                {
                    var track = Raw.GetRef(c, field);
                    if (track == IntPtr.Zero) { sb.AppendLine($"[diag]  {label}: null"); continue; }
                    sb.AppendLine($"[diag]  {label}: Difficulties.Length={Raw.ArrayLength(Raw.GetRef(track, "Difficulties"))}");
                    var exp = Raw.Call(track, "get_Expert");
                    if (exp == IntPtr.Zero) continue;
                    DumpTimed(sb, label + ".expert.notes", Raw.GetRef(exp, "<Notes>k__BackingField"), 16);
                    DumpTimed(sb, label + ".expert.sustains", Raw.GetRef(exp, "<Sustains>k__BackingField"), 12);
                    DumpList(sb, label + ".powers", Raw.GetRef(track, "<Powers>k__BackingField"), 4);
                    DumpList(sb, label + ".solos", Raw.GetRef(track, "<Solos>k__BackingField"), 4);
                }

                DumpVocals(sb, Raw.GetRef(c, "<LeadVocals>k__BackingField"));

                var drums = Raw.GetRef(c, "<FourLaneDrums>k__BackingField");
                if (drums != IntPtr.Zero)
                {
                    sb.AppendLine($"[diag]  drums: Legacy={Raw.GetValue<bool>(drums, "<Legacy>k__BackingField")} Difficulties.Length={Raw.ArrayLength(Raw.GetRef(drums, "Difficulties"))}");
                    DumpList(sb, "drums.expert", Raw.Call(drums, "get_Expert"), 16);
                    DumpList(sb, "drums.powers", Raw.GetRef(drums, "<Powers>k__BackingField"), 4);
                    DumpList(sb, "drums.activations", Raw.GetRef(drums, "<Activations>k__BackingField"), 4);
                    DumpList(sb, "drums.body", Raw.GetRef(drums, "<BodyAnimations>k__BackingField"), 25);
                    DumpList(sb, "drums.legs", Raw.GetRef(drums, "<LegAnimations>k__BackingField"), 8);
                    DumpList(sb, "drums.hihat", Raw.GetRef(drums, "<HihatAnimations>k__BackingField"), 8);
                }
            }
            catch (Exception e) { sb.AppendLine($"[diag] dump error: {e}"); }
            Plugin.Log.LogInfo(sb.ToString());
        }

        private static void DumpVocals(StringBuilder sb, IntPtr track)
        {
            if (track == IntPtr.Zero) { sb.AppendLine("[diag]  vocals: null"); return; }
            sb.AppendLine($"[diag]  vocals: tuning={Raw.GetValue<int>(track, "TuningInMidiCents")} parts={Raw.ArrayLength(Raw.GetRef(track, "_parts"))}");
            DumpList(sb, "vocals.phrases", Raw.GetRef(track, "<VocalPhrases_1>k__BackingField"), 6);
            DumpList(sb, "vocals.power", Raw.GetRef(track, "<PowerPhrases>k__BackingField"), 3);
            DumpList(sb, "vocals.percussion", Raw.GetRef(track, "<PlayablePercussion>k__BackingField"), 3);
            var parts = Raw.GetRef(track, "_parts");
            if (Raw.ArrayLength(parts) < 1) return;
            var part = Raw.ArrayRef(parts, 0);
            if (part == IntPtr.Zero) return;
            DumpList(sb, "vocals.spline", Raw.GetRef(part, "<NoteSpline>k__BackingField"), 40);
            var lyrics = Raw.GetRef(part, "<Lyrics>k__BackingField");
            if (lyrics == IntPtr.Zero) return;
            int count = Raw.CallValue<int>(lyrics, "get_Count");
            var arr = Raw.GetRef(lyrics, "_buffer");
            sb.AppendLine($"[diag]  vocals.lyrics: count={count}");
            for (int i = 0; i < Math.Min(count, 30) && arr != IntPtr.Zero; i++)
            {
                byte* e = (byte*)arr + 4 * IntPtr.Size + i * 16;
                string text = Il2CppInterop.Runtime.IL2CPP.Il2CppStringToManaged(*(IntPtr*)(e + 8));
                sb.AppendLine($"[diag]    [{i}] us={*(long*)e} \"{text}\"");
            }
        }

        private static void DumpList(StringBuilder sb, string label, IntPtr list, int max)
        {
            if (list == IntPtr.Zero) { sb.AppendLine($"[diag]  {label}: null"); return; }
            int count = Raw.GetValue<int>(list, "<Count>k__BackingField");
            int bytes = count > 0 ? Raw.CallValue<int>(list, "get_CountInBytes") : 0;
            int stride = count > 0 ? bytes / count : 0;
            sb.AppendLine($"[diag]  {label}: count={count} stride={stride}");
            var data = (byte*)Raw.GetValue<IntPtr>(list, "<Data>k__BackingField");
            for (int i = 0; i < Math.Min(count, max) && data != null; i++)
                sb.AppendLine($"[diag]    [{i}] {Hex(data + i * stride, stride)}");
        }

        private static void DumpTimed(StringBuilder sb, string label, IntPtr coll, int max)
        {
            if (coll == IntPtr.Zero) { sb.AppendLine($"[diag]  {label}: null"); return; }
            int len = Raw.GetValue<int>(coll, "<Length>k__BackingField");
            int total = len > 0 ? Raw.CallValue<int>(coll, "get_TotalBytes") : 0;
            int elem = len > 0 ? total / len - 16 : 0;
            sb.AppendLine($"[diag]  {label}: length={len} totalBytes={total} elemSize~{elem}");
            var t = (long*)Raw.GetValue<IntPtr>(coll, "<Ticks>k__BackingField");
            var u = (long*)Raw.GetValue<IntPtr>(coll, "<Microseconds>k__BackingField");
            var e = (byte*)Raw.GetValue<IntPtr>(coll, "<Elements>k__BackingField");
            for (int i = 0; i < Math.Min(len, max) && t != null; i++)
                sb.AppendLine($"[diag]    [{i}] tick={t[i]} us={u[i]} elem={Hex(e + i * elem, Math.Max(elem, 1))}");
        }

        private static string Hex(byte* p, int n)
        {
            var sb = new StringBuilder(n * 3);
            for (int i = 0; i < n; i++) sb.Append(p[i].ToString("x2")).Append(i % 8 == 7 ? " | " : " ");
            return sb.ToString().TrimEnd(' ', '|');
        }
    }
}
