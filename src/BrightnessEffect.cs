using System;
using System.Runtime.InteropServices;
using Windows.Graphics.Effects;
using Windows.UI.Composition;

namespace WinMira
{
    [ComVisible(true)]
    [Guid("2FC57384-A068-44D7-A331-30982FCF7177")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IGraphicsEffectInterop
    {
        [PreserveSig] int GetEffectId(out Guid id);
        [PreserveSig] int GetNamedPropertyMapping([MarshalAs(UnmanagedType.LPWStr)] string name, out uint index, out uint mapping);
        [PreserveSig] int GetPropertyCount(out uint count);
        [PreserveSig] int GetProperty(uint index, out IntPtr value);
        [PreserveSig] int GetSource(uint index, out IntPtr source);
        [PreserveSig] int GetSourceCount(out uint count);
    }

    [ComVisible(true)]
    [ClassInterface(ClassInterfaceType.None)]
    public sealed class BrightnessEffect : IGraphicsEffect, IGraphicsEffectSource, IGraphicsEffectInterop
    {
        const int InvalidArgument = unchecked((int)0x80070057);
        readonly IGraphicsEffectSource source;
        readonly float[] matrix;

        BrightnessEffect(float gain)
        {
            Name = "Brightness";
            source = new CompositionEffectSourceParameter("PhoneVideo");
            matrix = new[] { gain, 0f, 0f, 0f, 0f, gain, 0f, 0f, 0f, 0f, gain, 0f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 0f };
        }

        internal static CompositionEffectBrush Create(Compositor compositor, CompositionBrush video, float gain)
        {
            using (var effect = compositor.CreateEffectFactory(new BrightnessEffect(gain)))
            {
                var brush = effect.CreateBrush();
                brush.SetSourceParameter("PhoneVideo", video);
                return brush;
            }
        }

        public string Name { get; set; }
        public int GetEffectId(out Guid id) { id = new Guid("921F03D6-641C-47DF-852D-B4BB6153AE11"); return 0; }
        public int GetPropertyCount(out uint count) { count = 3; return 0; }
        public int GetSourceCount(out uint count) { count = 1; return 0; }
        public int GetNamedPropertyMapping(string name, out uint index, out uint mapping)
        {
            index = 0; mapping = 1;
            if (name == "ColorMatrix") return 0;
            if (name == "AlphaMode") { index = 1; return 0; }
            if (name == "ClampOutput") { index = 2; return 0; }
            return InvalidArgument;
        }

        public int GetProperty(uint index, out IntPtr value)
        {
            value = IntPtr.Zero;
            if (index > 2) return InvalidArgument;
            IntPtr factory = IntPtr.Zero, className = IntPtr.Zero, boxed = IntPtr.Zero;
            try
            {
                const string runtimeClass = "Windows.Foundation.PropertyValue";
                Marshal.ThrowExceptionForHR(WindowsCreateString(runtimeClass, runtimeClass.Length, out className));
                Guid statics = new Guid("629BDBC8-D932-4FF4-96B9-8D96C5C1E858");
                Marshal.ThrowExceptionForHR(RoGetActivationFactory(className, ref statics, out factory));
                // Slots in the Windows.Foundation.IPropertyValueStatics ABI, after IInspectable.
                int result;
                if (index == 0) result = Call<CreateSingleArray>(factory, 33)(factory, (uint)matrix.Length, matrix, out boxed);
                else if (index == 1) result = Call<CreateUInt32>(factory, 11)(factory, 1, out boxed);
                else result = Call<CreateBoolean>(factory, 17)(factory, 1, out boxed);
                if (result < 0) return result;
                Guid property = new Guid("4BD682DD-7554-40E9-9A9B-82654EDE7E62");
                return Marshal.QueryInterface(boxed, ref property, out value);
            }
            catch (Exception error) { return Marshal.GetHRForException(error); }
            finally
            {
                if (boxed != IntPtr.Zero) Marshal.Release(boxed);
                if (factory != IntPtr.Zero) Marshal.Release(factory);
                if (className != IntPtr.Zero) WindowsDeleteString(className);
            }
        }

        public int GetSource(uint index, out IntPtr result)
        {
            result = IntPtr.Zero;
            return index == 0 ? GetInterface(source, typeof(IGraphicsEffectSource).GUID, out result) : InvalidArgument;
        }

        static int GetInterface(object value, Guid iid, out IntPtr result)
        {
            result = IntPtr.Zero;
            try
            {
                var inspectable = Marshal.GetIUnknownForObject(value);
                try { return Marshal.QueryInterface(inspectable, ref iid, out result); }
                finally { Marshal.Release(inspectable); }
            }
            catch (Exception error) { return Marshal.GetHRForException(error); }
        }

        static T Call<T>(IntPtr instance, int slot) where T : class
        {
            var pointer = Marshal.ReadIntPtr(Marshal.ReadIntPtr(instance), slot * IntPtr.Size);
            return Marshal.GetDelegateForFunctionPointer(pointer, typeof(T)) as T;
        }

        [DllImport("combase.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        static extern int WindowsCreateString(string text, int length, out IntPtr value);
        [DllImport("combase.dll")] static extern int WindowsDeleteString(IntPtr value);
        [DllImport("combase.dll")] static extern int RoGetActivationFactory(IntPtr className, ref Guid iid, out IntPtr factory);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int CreateSingleArray(IntPtr self, uint length,
            [MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 1)] float[] data, out IntPtr value);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int CreateUInt32(IntPtr self, uint data, out IntPtr value);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int CreateBoolean(IntPtr self, byte data, out IntPtr value);
    }
}
