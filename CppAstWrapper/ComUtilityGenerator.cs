using System.Text;

namespace Cpp2CS.CppAstWrapper;

internal class ComUtilityGenerator
{
    public static void Generate(StringBuilder sb)
    {
        sb.AppendLine(
            """
            // --- Com Utility ---                
            [StructLayout(LayoutKind.Sequential)]
            public struct BOOL : IEquatable<BOOL>
            {
                int _intValue;
                public BOOL(bool value) => _intValue = value ? 1 : 0;
                public BOOL(int value) => _intValue = value != 0 ? 1 : 0;

                public bool Equals(BOOL other) => (_intValue != 0) == (other._intValue != 0);

                public static implicit operator bool(BOOL value) => value._intValue != 0;
            }

            public unsafe interface IComObj<T> where T : unmanaged
            {
                static abstract Guid IID { get; }
                HRESULT QueryInterface(Guid* riid, void** ppvObject);
                uint AddRef();
                uint Release();
            }

            public static unsafe class IComObjExtensions
            {
                public static void SetVTable<T>(
                    this ref T obj,
                    void** vtable)
                    where T : unmanaged, IComObj<T>
                {
                    fixed (T* p = &obj)
                    {
                        *(void***)p = vtable;
                    }
                }
            }

            public struct ComPtr
            {
                public unsafe static ComPtr<T> Create<T>(T* ptr) where T : unmanaged, IComObj<T>
                    => new ComPtr<T>(ptr);
            }
            
            public struct ComPtr<T> : IEquatable<ComPtr<T>>, IDisposable where T : unmanaged, IComObj<T>
            {
                public static ComPtr<T> Null { get; }

                static ComPtr()
                {
                    unsafe
                    {
                        Null = new ComPtr<T>(null);
                    }
                }

                private IntPtr _value;

                public unsafe T* Value => (T*)_value;
                public unsafe T** Address => (T**)Unsafe.AsPointer(ref _value);

                internal unsafe ComPtr(T* ptr)
                    => _value = (IntPtr)ptr;

                public void Dispose()
                {
                    var ptr = Interlocked.Exchange(ref _value, IntPtr.Zero);
                    if (ptr != IntPtr.Zero)
                    {
                        unsafe
                        {
                            ((T*)ptr)->Release();
                        }
                    }
                }

                public bool Equals(ComPtr<T> other)
                    => _value == other._value;

                public static bool operator ==(ComPtr<T> val1, ComPtr<T> val2)
                    => val1.Equals(val2);

                public static bool operator !=(ComPtr<T> val1, ComPtr<T> val2)
                    => !val1.Equals(val2);

                public override bool Equals(object? obj)
                {
                    return obj is ComPtr<T> && Equals((ComPtr<T>)obj);
                }

                public unsafe static implicit operator T*(ComPtr<T> ptr) => ptr.Value;

                public override int GetHashCode()
                    => _value.GetHashCode();

                public bool IsNull => _value == IntPtr.Zero;

                public ComPtr<TTo> As<TTo>() where TTo : unmanaged, IComObj<TTo>
                {
                    unsafe
                    {
                        void* ppv = null;
                        Guid iid = TTo.IID;
                        HRESULT hr = Value->QueryInterface(&iid, &ppv);
                        if (!hr.Succeeded)
                            return ComPtr<TTo>.Null;

                        return new ComPtr<TTo>((TTo*)ppv);
                    }
                }
            }

            public static class ComFactory
            {
                const int CLSCTX_INPROC_SERVER = 1;

                [DllImport("ole32.dll")]
                private static extern unsafe HRESULT CoCreateInstance(
                        in Guid rclsid,
                        IntPtr pUnkOuter,
                        uint dwClsContext,
                        in Guid riid,
                        out IntPtr ppv
                );

                public static unsafe ComPtr<T> Create<T>(in Guid clsid) where T : unmanaged, IComObj<T>
                {
                    const int CLSCTX_INPROC_SERVER = 1;
                    var iid = T.IID;
                    var hr = CoCreateInstance(in clsid, IntPtr.Zero, CLSCTX_INPROC_SERVER, in iid, out var pv);
                    hr.ThrowIfFailed();
                    return new ComPtr<T>((T*)pv);
                }

                public static unsafe bool TryCreate<T>(in Guid clsid, out ComPtr<T> ptr, out HRESULT hr) where T : unmanaged, IComObj<T>
                {
                    var iid = T.IID;
                    hr = CoCreateInstance(in clsid, IntPtr.Zero, CLSCTX_INPROC_SERVER, in iid, out var pv);
                    if (hr.Failed)
                    {
                        ptr = ComPtr<T>.Null;
                        return false;
                    }

                    unsafe
                    {
                        ptr = new ComPtr<T>((T*)pv);
                        return true;
                    }
                }
            }

            [StructLayout(LayoutKind.Sequential)]
            public struct HRESULT : IEquatable<HRESULT>, IEquatable<int>
            {
                private int _value;
                int Value => _value;

                public static HRESULT S_OK { get; } = 0x00000000;
                public static HRESULT S_FALSE { get; } = 0x00000001;

                public HRESULT(int value) => _value = value;
                public HRESULT(uint value) => _value = unchecked((int)value);

                public bool Succeeded => this.Value >= 0;
                public bool Failed => this.Value < 0;
                public bool IsOK => this.Value == 0;
                public bool IsNotOK => this.Value != 0;

                public static implicit operator int(HRESULT hr) => hr.Value;
                public static implicit operator uint(HRESULT hr) => unchecked((uint)hr.Value);
                public static implicit operator HRESULT(int value) => new HRESULT(value);
                public static implicit operator HRESULT(uint value) => new HRESULT(value);

                public static bool operator ==(HRESULT left, HRESULT right)
                    => left._value == right._value;

                public static bool operator !=(HRESULT left, HRESULT right)
                    => left._value != right._value;

                public static bool operator ==(HRESULT left, int right)
                    => left._value == right;

                public static bool operator !=(HRESULT left, int right)
                    => left._value != right;

                public bool Equals(HRESULT other)
                    => _value == other.Value;

                public bool Equals(int other)
                    => _value == other;

                public override bool Equals(object? obj)
                {
                    return obj switch
                    {
                        HRESULT hr => Equals(hr),
                        int value => Equals(value),
                        _ => false,
                    };
                }

                public override string ToString() => $"0x{_value:X8}";

                public override int GetHashCode() => _value;

                public HRESULT ThrowIfFailed()
                {
                    Marshal.ThrowExceptionForHR(_value);
                    return this;
                }
            }

            public unsafe static class GuidExtensions
            {
                public static Guid* Ptr(this ref Guid guid) => (Guid*)Unsafe.AsPointer(ref guid);

                public static uint Data1(this Guid guid)
                    => *(uint*)&guid;

                public static ushort Data2(this Guid guid)
                    => *(ushort*)((byte*)&guid + 4);

                public static ushort Data3(this Guid guid)
                    => *(ushort*)((byte*)&guid + 6);

                public static Span<byte> Data4(this ref Guid guid)
                    => new((byte*)Unsafe.AsPointer(ref guid) + 8, 8);
            }

            public static class CharSpanExtensions
            {
                public static string NativeString(this ReadOnlySpan<char> span)
                {
                    int length = span.IndexOf('\0');
                    return new string(span[..(length < 0 ? span.Length : length)]);
                }
            }

            """);
    }
}