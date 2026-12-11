using System;
using System.Collections.Generic;
using System.IO;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using RebirthClient.Common;
using RebirthClient.Common.Song;
using Encore.Songs;
using UnityEngine;

namespace Encore.Game
{
    /// Stand-in SongNode objects for custom songs. The game looks songs up by id in
    /// SongManager._songNodes; these nodes have no package stream behind them, so every
    /// method that would touch one is intercepted in Patches.cs.
    public static class FakeNodes
    {
        private static readonly Dictionary<IntPtr, CustomSong> ByPtr = new Dictionary<IntPtr, CustomSong>();
        private static readonly Dictionary<string, SongNode> ById = new Dictionary<string, SongNode>();
        private static readonly Dictionary<string, Texture2D> Art = new Dictionary<string, Texture2D>();

        public static CustomSong SongFor(SongNode node)
            => node != null && ByPtr.TryGetValue(node.Pointer, out var s) ? s : null;

        public static SongNode Get(string id)
        {
            var song = SongLibrary.Get(id);
            if (song == null) return null;
            if (ById.TryGetValue(id, out var node)) return node;

            var ptr = IL2CPP.il2cpp_object_new(Il2CppClassPointerStore<SongNode>.NativeClassPtr);
            Raw.Keep(ptr); // never collected
            Raw.SetRef(ptr, "<Id>k__BackingField", Raw.Str(id));
            node = new SongNode(ptr);
            ById[id] = node;
            ByPtr[ptr] = song;
            return node;
        }

        /// Puts every custom node into the game's node dictionary (safe to call repeatedly).
        public static void EnsureRegistered()
        {
            try
            {
                var mgr = GlobalVariables.Songs;
                if (mgr == null) return;
                var dict = mgr._songNodes;
                if (dict == null) return;
                foreach (var song in SongLibrary.All)
                    if (!dict.ContainsKey(song.Id)) dict[song.Id] = Get(song.Id);
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"Could not register custom song nodes: {e.Message}");
            }
        }

        /// Removes the custom nodes while custom songs are off. Lookups by id still work.
        public static void Unregister()
        {
            try
            {
                var dict = GlobalVariables.Songs?._songNodes;
                if (dict == null) return;
                foreach (var id in ById.Keys) dict.Remove(id);
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"Could not unregister custom song nodes: {e.Message}");
            }
        }

        private static IntPtr _upload;      // Texture2D method used to upload pixels
        private static string _uploadKind;
        private static bool _uploadSearched;

        /// Finds a pixel-upload method that survived IL2CPP stripping in this build.
        private static void FindUpload()
        {
            if (_uploadSearched) return;
            _uploadSearched = true;
            var klass = Il2CppClassPointerStore<Texture2D>.NativeClassPtr;
            var names = new List<string>();
            IntPtr iter = IntPtr.Zero, m;
            IntPtr rawPtr = IntPtr.Zero, setPix32 = IntPtr.Zero;
            while ((m = IL2CPP.il2cpp_class_get_methods(klass, ref iter)) != IntPtr.Zero)
            {
                string name = System.Runtime.InteropServices.Marshal.PtrToStringAnsi(IL2CPP.il2cpp_method_get_name(m));
                if (name == null || !(name.Contains("RawTextureData") || name.Contains("SetPixel") || name == "Apply")) continue;
                int n = (int)IL2CPP.il2cpp_method_get_param_count(m);
                var ps = new List<string>();
                for (uint i = 0; i < n; i++)
                    ps.Add(System.Runtime.InteropServices.Marshal.PtrToStringAnsi(IL2CPP.il2cpp_type_get_name(IL2CPP.il2cpp_method_get_param(m, i))));
                names.Add($"{name}({string.Join(", ", ps)})");
                if (name == "LoadRawTextureData" && n == 2 && ps[0] == "System.IntPtr" && ps[1] == "System.Int32") rawPtr = m;
                if (name == "SetPixels32" && n == 1 && ps[0] == "UnityEngine.Color32[]") setPix32 = m;
            }
            Plugin.Log.LogInfo("Texture2D upload methods: " + string.Join(", ", names));
            if (rawPtr != IntPtr.Zero) { _upload = rawPtr; _uploadKind = "LoadRawTextureData(IntPtr,int)"; }
            else if (setPix32 != IntPtr.Zero) { _upload = setPix32; _uploadKind = "SetPixels32(Color32[])"; }
            Plugin.Log.LogInfo($"Album art upload via: {_uploadKind ?? "none found"}");
        }

        /// Decodes PNG/JPEG with StbImageSharp and builds an RGBA32 texture.
        private static unsafe Texture2D DecodeTexture(byte[] file)
        {
            FindUpload();
            if (_upload == IntPtr.Zero) throw new MissingMethodException("No Texture2D pixel upload method in this build");

            var img = StbImageSharp.ImageResult.FromMemory(file, StbImageSharp.ColorComponents.RedGreenBlueAlpha);
            int w = img.Width, h = img.Height, stride = w * 4;
            // Unity textures start at the bottom row; images start at the top.
            var flipped = new byte[img.Data.Length];
            for (int y = 0; y < h; y++)
                Buffer.BlockCopy(img.Data, y * stride, flipped, (h - 1 - y) * stride, stride);

            Texture2D tex;
            try { tex = new Texture2D(w, h, TextureFormat.RGBA32, false); }
            catch { tex = new Texture2D(w, h); } // defaults to RGBA32 with mipmaps
            if (_uploadKind.StartsWith("LoadRawTextureData"))
            {
                fixed (byte* p = flipped)
                {
                    IntPtr ptr = (IntPtr)p; int len = flipped.Length;
                    Raw.Invoke(_upload, tex.Pointer, (IntPtr)(&ptr), (IntPtr)(&len));
                }
            }
            else
            {
                var colors = new Il2CppStructArray<Color32>(w * h);
                fixed (byte* p = flipped)
                {
                    // Color32 is 4 bytes (r,g,b,a), same layout as RGBA32.
                    var dst = (byte*)colors.Pointer + 4 * IntPtr.Size;
                    Buffer.MemoryCopy(p, dst, flipped.Length, flipped.Length);
                }
                Raw.Invoke(_upload, tex.Pointer, colors.Pointer);
            }
            try { tex.Apply(false, false); } catch { tex.Apply(); }
            return tex;
        }

        public static Texture2D AlbumArt(CustomSong song)
        {
            if (song.AlbumArtPath == null) return null;
            if (Art.TryGetValue(song.Id, out var tex) && tex != null) return tex;
            try
            {
                var bytes = File.ReadAllBytes(song.AlbumArtPath);
                tex = DecodeTexture(bytes);
                tex.name = "encore_art_" + song.Id;
                tex.hideFlags = HideFlags.DontUnloadUnusedAsset;
                Art[song.Id] = tex;
                return tex;
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"Album art for \"{song.Name}\": {e.Message}");
                return null;
            }
        }
    }
}
