using System;
using System.Runtime.InteropServices;
using Il2CppInterop.Runtime;

namespace Encore.Game
{
    /// Thin wrappers over the IL2CPP runtime API. Used to work with the game's generic
    /// native containers by name, so the plugin does not depend on how Il2CppInterop
    /// projects generic value types.
    public static unsafe class Raw
    {
        public static IntPtr ClassOf(IntPtr obj) => IL2CPP.il2cpp_object_get_class(obj);

        public static string ClassName(IntPtr klass)
            => klass == IntPtr.Zero ? "<null>" : Marshal.PtrToStringAnsi(IL2CPP.il2cpp_class_get_name(klass));

        public static IntPtr FindMethod(IntPtr klass, string name, int argc)
        {
            for (var k = klass; k != IntPtr.Zero; k = IL2CPP.il2cpp_class_get_parent(k))
            {
                var m = IL2CPP.il2cpp_class_get_method_from_name(k, name, argc);
                if (m != IntPtr.Zero) return m;
            }
            throw new MissingMethodException($"{ClassName(klass)}.{name}/{argc}");
        }

        public static IntPtr FindField(IntPtr klass, string name)
        {
            for (var k = klass; k != IntPtr.Zero; k = IL2CPP.il2cpp_class_get_parent(k))
            {
                var f = IL2CPP.il2cpp_class_get_field_from_name(k, name);
                if (f != IntPtr.Zero) return f;
            }
            throw new MissingFieldException($"{ClassName(klass)}.{name}");
        }

        /// Invokes an instance (obj != 0) or static method. Each arg is a pointer to the value
        /// (for reference-type args: the object pointer itself). Returns the raw result object
        /// (boxed for value types), or IntPtr.Zero for void.
        public static IntPtr Invoke(IntPtr method, IntPtr obj, params IntPtr[] args)
        {
            IntPtr exc = IntPtr.Zero;
            IntPtr result;
            fixed (IntPtr* a = args)
            {
                result = IL2CPP.il2cpp_runtime_invoke(method, obj, (void**)a, ref exc);
            }
            if (exc != IntPtr.Zero) throw new Il2CppInterop.Runtime.Il2CppException(exc);
            return result;
        }

        public static IntPtr Call(IntPtr obj, string name, params IntPtr[] args)
            => Invoke(FindMethod(ClassOf(obj), name, args.Length), obj, args);

        public static T CallValue<T>(IntPtr obj, string name, params IntPtr[] args) where T : unmanaged
        {
            var r = Call(obj, name, args);
            return r == IntPtr.Zero ? default : *(T*)IL2CPP.il2cpp_object_unbox(r);
        }

        public static void CallVoidInt(IntPtr obj, string name, int value) => Call(obj, name, (IntPtr)(&value));

        // ----- fields -----

        public static IntPtr GetRef(IntPtr obj, string field)
        {
            IntPtr v = IntPtr.Zero;
            IL2CPP.il2cpp_field_get_value(obj, FindField(ClassOf(obj), field), &v);
            return v;
        }

        public static T GetValue<T>(IntPtr obj, string field) where T : unmanaged
        {
            T v = default;
            IL2CPP.il2cpp_field_get_value(obj, FindField(ClassOf(obj), field), &v);
            return v;
        }

        public static void SetValue<T>(IntPtr obj, string field, T value) where T : unmanaged
            => IL2CPP.il2cpp_field_set_value(obj, FindField(ClassOf(obj), field), &value);

        public static void SetRef(IntPtr obj, string field, IntPtr value)
            => IL2CPP.il2cpp_field_set_value(obj, FindField(ClassOf(obj), field), (void*)value);

        /// Returns the object stored in a reference field, creating it with its
        /// parameterless constructor if it is null.
        public static IntPtr EnsureRef(IntPtr obj, string field)
        {
            var f = FindField(ClassOf(obj), field);
            IntPtr v = IntPtr.Zero;
            IL2CPP.il2cpp_field_get_value(obj, f, &v);
            if (v != IntPtr.Zero) return v;
            var klass = IL2CPP.il2cpp_class_from_type(IL2CPP.il2cpp_field_get_type(f));
            v = New(klass);
            IL2CPP.il2cpp_field_set_value(obj, f, (void*)v);
            return v;
        }

        public static IntPtr New(IntPtr klass)
        {
            IL2CPP.il2cpp_runtime_class_init(klass);
            var o = IL2CPP.il2cpp_object_new(klass);
            Invoke(FindMethod(klass, ".ctor", 0), o);
            return o;
        }

        // ----- arrays -----

        public static int ArrayLength(IntPtr arr) => arr == IntPtr.Zero ? 0 : (int)IL2CPP.il2cpp_array_length(arr);

        public static IntPtr ArrayRef(IntPtr arr, int i)
            => *(IntPtr*)((byte*)arr + 4 * IntPtr.Size + i * IntPtr.Size);

        // ----- strings / handles -----

        public static IntPtr Str(string s) => IL2CPP.ManagedStringToIl2Cpp(s ?? "");

        public static IntPtr Pin(IntPtr obj) => IL2CPP.il2cpp_gchandle_new(obj, true);
        public static IntPtr Keep(IntPtr obj) => IL2CPP.il2cpp_gchandle_new(obj, false);
        public static void Free(IntPtr handle) => IL2CPP.il2cpp_gchandle_free(handle);

        [ThreadStatic] private static bool _attached;
        /// Attach the current native thread (FMOD callbacks) to the IL2CPP domain.
        public static void EnsureAttached()
        {
            if (_attached) return;
            IL2CPP.il2cpp_thread_attach(IL2CPP.il2cpp_domain_get());
            _attached = true;
        }
    }

    /// Writes into the game's RebirthCommon.Lists.NativeList`1 (unmanaged growable array).
    public static unsafe class NativeListWriter
    {
        /// Resizes the list to `count` elements and returns a pointer to the element buffer
        /// together with the element stride the game uses.
        public static byte* Prepare(IntPtr list, int count, int minStride, out int stride)
        {
            Raw.Call(list, "Clear");
            if (count == 0) { stride = minStride; return null; }
            Raw.CallVoidInt(list, "set_Capacity", count);
            Raw.SetValue(list, "<Count>k__BackingField", count);
            int bytes = Raw.CallValue<int>(list, "get_CountInBytes");
            stride = bytes / count;
            if (stride < minStride)
                throw new InvalidOperationException($"NativeList stride {stride} < expected {minStride} ({Raw.ClassName(Raw.ClassOf(list))})");
            var data = (byte*)Raw.GetValue<IntPtr>(list, "<Data>k__BackingField");
            if (data == null) throw new InvalidOperationException("NativeList has no buffer after set_Capacity");
            new Span<byte>(data, bytes).Clear();
            return data;
        }

        public static void WriteSpans(IntPtr list, System.Collections.Generic.IReadOnlyList<(long startUs, long endUs)> spans)
        {
            var p = Prepare(list, spans.Count, 16, out int stride);
            for (int i = 0; i < spans.Count; i++)
            {
                *(long*)(p + i * stride) = spans[i].startUs;
                *(long*)(p + i * stride + 8) = spans[i].endUs;
            }
        }
    }

    /// Writes into RebirthCommon.Parsing.TimedCollection`1 (parallel tick / µs / element arrays).
    public static unsafe class TimedCollectionWriter
    {
        public static byte* Prepare(IntPtr coll, int count, int elemSize, out long* ticks, out long* micros)
        {
            Raw.CallVoidInt(coll, "Resize", count);
            int len = Raw.GetValue<int>(coll, "<Length>k__BackingField");
            if (len != count)
            {
                // Some versions keep Length separate from capacity.
                Raw.SetValue(coll, "<Length>k__BackingField", count);
            }
            ticks = (long*)Raw.GetValue<IntPtr>(coll, "<Ticks>k__BackingField");
            micros = (long*)Raw.GetValue<IntPtr>(coll, "<Microseconds>k__BackingField");
            var elems = (byte*)Raw.GetValue<IntPtr>(coll, "<Elements>k__BackingField");
            if (count > 0 && (ticks == null || micros == null || elems == null))
                throw new InvalidOperationException("TimedCollection buffers are null after Resize");
            if (count > 0)
            {
                int total = Raw.CallValue<int>(coll, "get_TotalBytes");
                int expected = count * (16 + elemSize);
                if (total < expected)
                    throw new InvalidOperationException($"TimedCollection TotalBytes {total} < expected {expected}");
                new Span<byte>(elems, count * elemSize).Clear();
            }
            return elems;
        }
    }
}
