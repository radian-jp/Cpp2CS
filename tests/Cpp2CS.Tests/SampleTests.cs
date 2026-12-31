using System.Reflection;
using System.Runtime.InteropServices;
using SampleInterop;

namespace Cpp2CS.Tests;

/// <summary>
/// Sample.h の出力を確かめる。
/// </summary>
/// <remarks>
/// 出力全体は、期待する出力（Sample\CppTypes.cs）との比較で確かめる。
/// CppTypes.cs は Cpp2CS で作ったものなので、値や配置が正しいことは、手で計算したものと比べて確かめる。
/// 出力を変えたときは、README.md の手順で CppTypes.cs を作り直し、差分を確認する。
/// </remarks>
[TestClass]
public class SampleTests
{
    private static string SampleFolder => Path.Combine(AppContext.BaseDirectory, "Sample");

    [TestMethod]
    public void 出力が期待どおり()
    {
        using var runner = new Cpp2CSRunner();
        foreach (var name in new[] { "Sample.h", "Sample.config.json" })
            File.Copy(Path.Combine(SampleFolder, name), Path.Combine(runner.Folder, name));

        var (exitCode, error) = runner.Run("Sample.config.json");

        Assert.AreEqual(0, exitCode, error);
        var expected = Cpp2CSRunner.ReadText(Path.Combine(SampleFolder, "CppTypes.cs")).Split('\n');
        var actual = runner.ReadOutput().Split('\n');
        for (var i = 0; i < Math.Min(expected.Length, actual.Length); i++)
            Assert.AreEqual(expected[i], actual[i], $"{i + 1} 行目");
        Assert.HasCount(expected.Length, actual);
    }

    [TestMethod]
    [DataRow("SAMPLE_DECIMAL", 100)]
    [DataRow("SAMPLE_NEGATIVE", -3)]
    [DataRow("SAMPLE_HEX", 0x10u)]
    [DataRow("SAMPLE_HEX_MAX", 0xFFFFFFFFu)]
    [DataRow("SAMPLE_INT64", 0x100000000ul)]
    [DataRow("SAMPLE_FLOAT", 1.5f)]
    [DataRow("SAMPLE_DOUBLE", 0.25)]
    [DataRow("SAMPLE_STRING", "sample")]
    [DataRow("SAMPLE_ALIAS", 1024)]
    [DataRow("SAMPLE_ADD", 1092)]
    [DataRow("SAMPLE_SUBTRACT", 0xFFFFFFF0u)]
    [DataRow("SAMPLE_INT_MIN", int.MinValue)]
    [DataRow("SAMPLE_CAST", 0xFFFFFFFFu)]
    [DataRow("SAMPLE_FLAG_A", 0x10u)]
    [DataRow("SAMPLE_FLAGS", 0x13u)]
    [DataRow("SAMPLE_FLOAT_MAX", float.MaxValue)]
    [DataRow("SAMPLE_IOCTL_QUERY", 0x002D1400u)]
    [DataRow("SAMPLE_RESOURCE", 32512)]
    [DataRow("SAMPLE_HANDLE", -1)]
    [DataRow("ABC_ONE", 7u)]
    [DataRow("XYZ_TWO", 8u)]
    public void 定数の値と型が正しい(string name, object expected)
        => Assert.AreEqual(expected, typeof(Constants).GetField(name)?.GetRawConstantValue());

    [TestMethod]
    [DataRow("SAMPLE_CODE")]
    [DataRow("SAMPLE_INITIALIZER")]
    [DataRow("SAMPLE_WIDE_STRING")]
    [DataRow("SAMPLE_TYPE")]
    [DataRow("SAMPLE_EMPTY")]
    public void 数値にならないマクロは出力しない(string name)
        => Assert.IsNull(typeof(Constants).GetField(name));

    [TestMethod]
    public unsafe void 構造体の配置がCppと同じ()
    {
        Assert.AreEqual(64, sizeof(SAMPLE_DATA));
        Assert.AreEqual(16, sizeof(SAMPLE_EXTRA));

        SAMPLE_DATA data;
        var start = (byte*)&data;
        int Offset(void* field) => (int)((byte*)field - start);
        Assert.AreEqual(8, Offset(&data.kind));
        Assert.AreEqual(12, Offset(&data.points));
        Assert.AreEqual(28, Offset(&data.name));
        Assert.AreEqual(48, Offset(&data.window));
        // 共用体
        Assert.AreEqual(56, Offset(&data.large));
        Assert.AreEqual(56, Offset(&data.point));
    }

    [TestMethod]
    public unsafe void 継承元の項目も含めて配置がCppと同じ()
    {
        Assert.AreEqual(20, sizeof(SAMPLE_CHILD));

        SAMPLE_CHILD child;
        var start = (byte*)&child;
        int Offset(void* field) => (int)((byte*)field - start);
        Assert.AreEqual(0, Offset(&child.size));
        Assert.AreEqual(4, Offset(&child.flags));
        // 継承元の末尾の余白（6～7）の後
        Assert.AreEqual(8, Offset(&child.extra));
        Assert.AreEqual(10, Offset(&child.device));
    }

    [TestMethod]
    public void 列挙型の大きさと値が正しい()
    {
        Assert.AreEqual(typeof(byte), Enum.GetUnderlyingType(typeof(SAMPLE_SMALL)));
        Assert.AreEqual(0x80000000u, (uint)SAMPLE_KIND.SAMPLE_KIND_LAST);
    }

    [TestMethod]
    public void GUIDが正しい()
    {
        var guid = new Guid("01234567-89AB-CDEF-0123-456789ABCDEF");
        Assert.AreEqual(guid, Guids.SAMPLE_GUID);
        Assert.AreEqual(guid, PropertyKeys.SAMPLE_KEY.fmtid);
        Assert.AreEqual(12u, PropertyKeys.SAMPLE_KEY.pid);
        Assert.AreEqual(new Guid("11111111-2222-3333-4444-555555555555"), ISampleBase.IID);
        Assert.AreEqual(new Guid("AAAAAAAA-BBBB-CCCC-DDDD-EEEEEEEEEEEE"), ISample.IID);
    }

    /// <summary>
    /// 偽の vtable を使い、継承元のメソッドから順に並んでいることを確かめる。
    /// </summary>
    [TestMethod]
    public unsafe void COMのメソッドを正しい順番で呼び出す()
    {
        // IUnknown の3つの後に、GetKind、Reset、GetPoint、GetBase が並ぶ
        var vtable = stackalloc void*[7];
        vtable[3] = (delegate* unmanaged[Stdcall]<void*, int*, int>)&GetKind;
        vtable[6] = (delegate* unmanaged[Stdcall]<void*, Guid*, void**, int>)&GetBase;
        ISample sample = default;
        sample.SetVTable(vtable);

        int kind;
        Assert.AreEqual(3, (int)sample.GetKind(&kind));
        Assert.AreEqual(33, kind);
        Assert.AreEqual(6, (int)sample.GetBase(null, null));
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvStdcall)])]
    private static unsafe int GetKind(void* self, int* kind)
    {
        *kind = 33;
        return 3;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvStdcall)])]
    private static unsafe int GetBase(void* self, Guid* riid, void** result) => 6;

    [TestMethod]
    public void ANSI版の関数は出力しない()
    {
        var names = typeof(Sample).GetMethods(BindingFlags.Public | BindingFlags.Static).Select(x => x.Name);
        CollectionAssert.AreEquivalent(new[] { "SampleClose", "SampleGetDataW" }, names.ToArray());
    }
}
