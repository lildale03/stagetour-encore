using System;
using System.Collections.Generic;
using System.Linq;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Encore.Charts;
using Encore.Songs;
using RebirthCommon.Parsing;
using RebirthCommon.Parsing.Drums;
using RebirthCommon.Parsing.Guitar;
using RebirthCommon.Parsing.Vocals;
using RebirthCommon.Song;

namespace Encore.Game
{
    /// Builds the game's SongEntry (song list metadata) for a custom song.
    public static class EntryBuilder
    {
        /// Settings copied from an official song so engine timing behaves the same.
        public static SettingsInfo? TemplateSettings;

        public static SongEntry Build(CustomSong song)
        {
            var info = new SongInfo
            {
                Name = new StringGroup(song.Name),
                Artist = new Il2CppReferenceArray<StringGroup>(new[] { new StringGroup(Names.Artist(song.Artist)) }),
                Album = new StringGroup(Names.Album(song.Album)),
                // The music library reads Genre[0] and SubGenre[0] unconditionally.
                Genre = new Il2CppStringArray(GenresFor(song)),
                SubGenre = new Il2CppStringArray(new[] { Names.Genre(song.Ini.Get("sub_genre", "")) }),
                Year = song.Year,
                AlbumTrack = song.Ini.GetInt("album_track", 0),
                SongLength = song.SongLengthMs,
                BPM = new Il2CppStructArray<float>(new[] { song.Bpm > 0 ? (float)song.Bpm : 120f }),
                CoverArtist = new Il2CppReferenceArray<StringGroup>(0),
                OriginalArtist = new Il2CppReferenceArray<StringGroup>(0),
                AlbumOrganizer = new Il2CppStringArray(Array.Empty<string>()),
                Source = SourceManifest.Base,
            };

            var chartInfo = new ChartInfo
            {
                Author = new Il2CppStringArray(new[] { song.Charter.Length > 0 ? song.Charter : "Unknown" }),
                PreviewStart = (uint)song.PreviewStartMs,
                LoadingPhrase = new Il2CppStringArray(new[] { song.Ini.Get("loading_phrase", "Custom song") }),
                FileSize = 0,
                ChartHash = new Il2CppStructArray<byte>(32),
                AudioHash = new Il2CppStructArray<byte>(32),
                Hidden = new Il2CppSystem.Nullable<bool>(false),
            };

            var credits = new CreditsInfo();
            var empty = new Il2CppStringArray(Array.Empty<string>());
            credits.AlbumCoverArtist = empty; credits.Arranger = empty; credits.Composer = empty;
            credits.CourtesyOf = empty; credits.Engineer = empty; credits.Masterer = empty;
            credits.Mixer = empty; credits.Performer = empty; credits.Producer = empty;
            credits.Publisher = empty; credits.Writer = empty; credits.Licenses = empty; credits.Links = empty;

            var diffs = BuildDifficulties(song);
            var settings = TemplateSettings ?? new SettingsInfo { HopoThreshold = 170, SustainCutoff = 160, SustainGap = 0 };

            var entry = new SongEntry(song.Id, info, chartInfo, diffs, settings, credits);
            entry.IsEnabled = true;
            return entry;
        }

        /// Genre list: canonical spelling, no duplicates, plus the "Custom Songs" tag.
        private static string[] GenresFor(CustomSong song)
        {
            var list = new List<string>();
            string g = Names.Genre(song.Genre);
            list.Add(g.Length > 0 ? g : Names.Genre("Unknown"));
            if (Plugin.CfgCustomGenre.Value)
            {
                string tag = Names.Genre(Plugin.CustomGenreName);
                if (!list.Contains(tag)) list.Add(tag);
            }
            return list.ToArray();
        }

        private static DifficultyInfo BuildDifficulties(CustomSong song)
        {
            var m = song.Meta ?? new SongMeta();
            var d = new DifficultyInfo { Band = Rating(song, "diff_band", 3) };
            if (m.GuitarDiffs != 0)
                d.LeadGuitar = GuitarRadar(m.GuitarDiffs, Rating(song, "diff_guitar", 3));
            if (m.BassDiffs != 0)
                d.RhythmGuitar = GuitarRadar(m.BassDiffs, Rating(song, song.Ini.Has("diff_bass") ? "diff_bass" : "diff_rhythm", 3));
            if (m.DrumDiffs != 0)
            {
                d.Drums = DrumRadar(m.DrumDiffs, Rating(song, "diff_drums", 3));
                if (!m.DrumsLegacy) d.ProDrums = DrumRadar(m.DrumDiffs, Rating(song, "diff_drums_real", Rating(song, "diff_drums", 3)));
            }
            if (m.HasVocals && Plugin.CfgVocals.Value)
                d.Vocals = new Il2CppSystem.Nullable<VocalsIntensityRadar>(new VocalsIntensityRadar
                {
                    Rating = Rating(song, "diff_vocals", 3), Density = 0.5f, Peak = 0.5f, Pitch = 0.5f, Breath = 0.5f, Talkie = 0f,
                });
            return d;
        }

        private static float Rating(CustomSong song, string key, float fallback)
        {
            int v = song.Ini.GetInt(key, -1);
            float r = v < 0 ? fallback : v;
            return r * Plugin.CfgRatingScale.Value;
        }

        private static RadarGroup<GuitarIntensityRadar> GuitarRadar(byte diffs, float rating)
        {
            var g = new RadarGroup<GuitarIntensityRadar>();
            Il2CppSystem.Nullable<GuitarIntensityRadar> R(int diff) =>
                (diffs & (1 << diff)) != 0
                    ? new Il2CppSystem.Nullable<GuitarIntensityRadar>(new GuitarIntensityRadar { Rating = rating, Density = 0.5f, Peak = 0.5f })
                    : new Il2CppSystem.Nullable<GuitarIntensityRadar>();
            g.Easy = R(0); g.Medium = R(1); g.Hard = R(2); g.Expert = R(3);
            return g;
        }

        private static RadarGroup<DrumsIntensityRadar> DrumRadar(byte diffs, float rating)
        {
            var g = new RadarGroup<DrumsIntensityRadar>();
            Il2CppSystem.Nullable<DrumsIntensityRadar> R(int diff) =>
                (diffs & (1 << diff)) != 0
                    ? new Il2CppSystem.Nullable<DrumsIntensityRadar>(new DrumsIntensityRadar { Rating = rating, Density = 0.5f, Peak = 0.5f })
                    : new Il2CppSystem.Nullable<DrumsIntensityRadar>();
            g.Easy = R(0); g.Medium = R(1); g.Hard = R(2); g.Expert = R(3);
            return g;
        }
    }
}
