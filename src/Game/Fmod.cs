using System;
using System.Runtime.InteropServices;

namespace Encore.Game
{
    /// Direct P/Invoke into the game's fmodstudio.dll (which also exports the FMOD core API).
    internal static unsafe class Fmod
    {
        private const string Dll = "fmodstudio";

        public const int OK = 0;
        public const int ERR_FILE_EOF = 13;

        public const uint MODE_LOOP_OFF = 0x1;
        public const uint MODE_2D = 0x8;
        public const uint MODE_CREATESTREAM = 0x80;
        public const uint MODE_OPENUSER = 0x400;
        public const uint MODE_OPENONLY = 0x2000;
        public const uint MODE_ACCURATETIME = 0x4000;
        public const uint MODE_CREATESAMPLE = 0x100;
        public const uint MODE_OPENRAW = 0x1000;
        public const uint MODE_OPENMEMORY_POINT = 0x10000000;

        public const uint TIMEUNIT_MS = 1, TIMEUNIT_PCM = 2, TIMEUNIT_PCMBYTES = 4;

        public const int FORMAT_PCM8 = 1, FORMAT_PCM16 = 2, FORMAT_PCM24 = 3, FORMAT_PCM32 = 4, FORMAT_PCMFLOAT = 5;

        public const uint CB_CREATE_PROGRAMMER_SOUND = 0x80;
        public const uint CB_DESTROY_PROGRAMMER_SOUND = 0x100;
        public const uint CB_STARTING = 0x4, CB_STARTED = 0x8, CB_START_FAILED = 0x40;

        [StructLayout(LayoutKind.Sequential)]
        public struct ProgrammerSoundProperties
        {
            public IntPtr name;
            public IntPtr sound;
            public int subsoundIndex;
        }

        // Layout matches FMOD.CREATESOUNDEXINFO shipped with the game (FMOD 2.02/2.03).
        [StructLayout(LayoutKind.Sequential)]
        public struct CreateSoundExInfo
        {
            public int cbsize;
            public uint length;
            public uint fileoffset;
            public int numchannels;
            public int defaultfrequency;
            public int format;
            public uint decodebuffersize;
            public int initialsubsound;
            public int numsubsounds;
            public IntPtr inclusionlist;
            public int inclusionlistnum;
            public IntPtr pcmreadcallback;
            public IntPtr pcmsetposcallback;
            public IntPtr nonblockcallback;
            public IntPtr dlsname;
            public IntPtr encryptionkey;
            public int maxpolyphony;
            public IntPtr userdata;
            public int suggestedsoundtype;
            public IntPtr fileuseropen;
            public IntPtr fileuserclose;
            public IntPtr fileuserread;
            public IntPtr fileuserseek;
            public IntPtr fileuserasyncread;
            public IntPtr fileuserasynccancel;
            public IntPtr fileuserdata;
            public int filebuffersize;
            public int channelorder;
            public IntPtr initialsoundgroup;
            public uint initialseekposition;
            public uint initialseekpostype;
            public int ignoresetfilesystem;
            public uint audioqueuepolicy;
            public uint minmidigranularity;
            public int nonblockthreadid;
            public IntPtr fsbguid;
        }

        [DllImport(Dll)] public static extern int FMOD_Studio_System_GetCoreSystem(IntPtr studio, out IntPtr core);
        [DllImport(Dll)] public static extern int FMOD_Studio_System_GetEventByID(IntPtr studio, ref Guid id, out IntPtr desc);
        [DllImport(Dll)] public static extern int FMOD_Studio_System_GetEvent(IntPtr studio, byte[] pathUtf8, out IntPtr desc);
        [DllImport(Dll)] public static extern int FMOD_Studio_System_GetBankCount(IntPtr studio, out int count);
        [DllImport(Dll)] public static extern int FMOD_Studio_System_GetBankList(IntPtr studio, [Out] IntPtr[] banks, int capacity, out int count);
        [DllImport(Dll)] public static extern int FMOD_Studio_Bank_GetEventCount(IntPtr bank, out int count);
        [DllImport(Dll)] public static extern int FMOD_Studio_Bank_GetEventList(IntPtr bank, [Out] IntPtr[] events, int capacity, out int count);
        [DllImport(Dll)] public static extern int FMOD_Studio_EventDescription_GetPath(IntPtr desc, [Out] byte[] path, int size, out int retrieved);
        [DllImport(Dll)] public static extern int FMOD_Studio_EventDescription_CreateInstance(IntPtr desc, out IntPtr instance);
        [DllImport(Dll)] public static extern int FMOD_Studio_EventInstance_SetCallback(IntPtr instance, IntPtr callback, uint mask);
        [DllImport(Dll)] public static extern int FMOD_Studio_EventInstance_SetUserData(IntPtr instance, IntPtr userdata);
        [DllImport(Dll)] public static extern int FMOD_Studio_EventInstance_Start(IntPtr instance);
        [DllImport(Dll)] public static extern int FMOD_Studio_EventInstance_SetPaused(IntPtr instance, int paused);
        [DllImport(Dll)] public static extern int FMOD_Studio_EventInstance_GetUserData(IntPtr instance, out IntPtr userdata);

        [DllImport(Dll, EntryPoint = "FMOD5_System_CreateSound")]
        public static extern int FMOD_System_CreateSound(IntPtr system, byte[] nameUtf8, uint mode, ref CreateSoundExInfo exinfo, out IntPtr sound);
        [DllImport(Dll, EntryPoint = "FMOD5_System_CreateSound")]
        public static extern int FMOD_System_CreateSound(IntPtr system, byte[] nameUtf8, uint mode, IntPtr exinfo, out IntPtr sound);
        [DllImport(Dll, EntryPoint = "FMOD5_System_CreateSound")]
        public static extern int FMOD_System_CreateSound(IntPtr system, IntPtr data, uint mode, ref CreateSoundExInfo exinfo, out IntPtr sound);
        [DllImport(Dll, EntryPoint = "FMOD5_Sound_Release")] public static extern int FMOD_Sound_Release(IntPtr sound);
        [DllImport(Dll, EntryPoint = "FMOD5_Sound_GetLength")] public static extern int FMOD_Sound_GetLength(IntPtr sound, out uint length, uint unit);
        [DllImport(Dll, EntryPoint = "FMOD5_Sound_GetFormat")] public static extern int FMOD_Sound_GetFormat(IntPtr sound, out int type, out int format, out int channels, out int bits);
        [DllImport(Dll, EntryPoint = "FMOD5_Sound_GetDefaults")] public static extern int FMOD_Sound_GetDefaults(IntPtr sound, out float frequency, out int priority);
        [DllImport(Dll, EntryPoint = "FMOD5_Sound_ReadData")] public static extern int FMOD_Sound_ReadData(IntPtr sound, void* buffer, uint length, out uint read);
        [DllImport(Dll, EntryPoint = "FMOD5_Sound_SeekData")] public static extern int FMOD_Sound_SeekData(IntPtr sound, uint pcm);
        [DllImport(Dll, EntryPoint = "FMOD5_Sound_GetUserData")] public static extern int FMOD_Sound_GetUserData(IntPtr sound, out IntPtr userdata);

        public static byte[] Utf8Z(string s)
        {
            var b = System.Text.Encoding.UTF8.GetBytes(s);
            Array.Resize(ref b, b.Length + 1);
            return b;
        }

        public static void Check(int result, string what)
        {
            if (result != OK) throw new InvalidOperationException($"FMOD error {result} in {what}");
        }
    }
}
