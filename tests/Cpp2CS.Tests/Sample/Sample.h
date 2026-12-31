// 自動テスト用のヘッダー。Cpp2CS が出力できるものを、数個ずつ定義する。
// 変えたら、期待する出力（CppTypes.cs）と SampleTests.cs も直す。
#pragma once

#include <windows.h>
#include <unknwn.h>
#include <propkeydef.h>

// --- 数値だけのマクロ ---
#define SAMPLE_DECIMAL 100
#define SAMPLE_NEGATIVE (-3)
#define SAMPLE_HEX 0x10
#define SAMPLE_HEX_MAX 0xFFFFFFFF
#define SAMPLE_INT64 0x100000000LL
#define SAMPLE_FLOAT 1.5f
#define SAMPLE_DOUBLE 0.25
#define SAMPLE_STRING "sample"

// --- 計算が必要なマクロ ---
#define SAMPLE_BASE 0x0400
#define SAMPLE_ALIAS SAMPLE_BASE
#define SAMPLE_ADD (SAMPLE_BASE + 68)
#define SAMPLE_SUBTRACT (0U - 16U)
#define SAMPLE_INT_MIN (-2147483647 - 1)
#define SAMPLE_CAST ((DWORD)-1)
#define SAMPLE_FLAG_A (1 << 4)
#define SAMPLE_FLAGS (SAMPLE_FLAG_A | SAMPLE_HEX_MAX & 0x3)
#define SAMPLE_FLOAT_MAX 3.402823466e+38F

// 引数のあるマクロは出力せず、それを使った値は出力する（CTL_CODE と同じ形）
#define SAMPLE_CODE(type, function, method, access) (((type) << 16) | ((access) << 14) | ((function) << 2) | (method))
#define SAMPLE_IOCTL_BASE 0x2d
#define SAMPLE_IOCTL_QUERY SAMPLE_CODE(SAMPLE_IOCTL_BASE, 0x500, 0, 0)

// 数値をポインターに変えたもの
#define SAMPLE_RESOURCE MAKEINTRESOURCEW(32512)
#define SAMPLE_HANDLE ((HWND)-1)

// --- 出力しないマクロ ---
#define SAMPLE_INITIALIZER { 1, 2 }
#define SAMPLE_WIDE_STRING L"sample"
#define SAMPLE_TYPE unsigned int
#define SAMPLE_EMPTY

// --- 列挙型 ---
typedef enum tagSAMPLE_KIND
{
    SAMPLE_KIND_NONE = 0,
    SAMPLE_KIND_FIRST = 1,
    SAMPLE_KIND_LAST = 0x80000000
} SAMPLE_KIND;

enum SAMPLE_SMALL : unsigned char
{
    SAMPLE_SMALL_ONE = 1
};

// 名前のない列挙型。要素に共通する部分があれば、それを名前にする
enum
{
    SAMPLE_UNNAMED_ONE = 1,
    SAMPLE_UNNAMED_TWO = 2
};

// 共通する部分がなければ、定数にする
enum
{
    ABC_ONE = 7,
    XYZ_TWO = 8
};

// --- 構造体 ---
typedef struct tagSAMPLE_POINT
{
    int x;
    int y;
} SAMPLE_POINT;

typedef struct tagSAMPLE_DATA
{
    DWORD size;
    BOOL enabled;
    SAMPLE_KIND kind;
    SAMPLE_POINT points[2];
    WCHAR name[8];
    HWND window;
    union
    {
        ULONGLONG large;
        SAMPLE_POINT point;
    };
} SAMPLE_DATA;

// 継承している構造体（MONITORINFOEXW と同じ形）。継承元の末尾に、2 バイトの余白がある
typedef struct SAMPLE_PARENT
{
    DWORD size;
    WORD flags;
} SAMPLE_PARENT;

typedef struct SAMPLE_CHILD : public SAMPLE_PARENT
{
    WORD extra;
    WCHAR device[4];
} SAMPLE_CHILD;

// 関数からはたどれない構造体（設定の Structs で指定する）
typedef struct SAMPLE_EXTRA
{
    short value;
    void* pointer;
} SAMPLE_EXTRA;

// --- 関数 ---
extern "C"
{
    HRESULT WINAPI SampleGetDataA(LPCSTR name, SAMPLE_DATA* data);
    HRESULT WINAPI SampleGetDataW(LPCWSTR name, SAMPLE_DATA* data);
    BOOL WINAPI SampleClose(HANDLE handle);
}

// --- COM インターフェース ---
MIDL_INTERFACE("11111111-2222-3333-4444-555555555555")
ISampleBase : public IUnknown
{
public:
    virtual HRESULT STDMETHODCALLTYPE GetKind(SAMPLE_KIND* kind) = 0;
};

MIDL_INTERFACE("AAAAAAAA-BBBB-CCCC-DDDD-EEEEEEEEEEEE")
ISample : public ISampleBase
{
public:
    virtual void STDMETHODCALLTYPE Reset() = 0;
    // 構造体を返すメソッドは、呼び出し方が変わる
    virtual SAMPLE_POINT STDMETHODCALLTYPE GetPoint() = 0;
    virtual HRESULT STDMETHODCALLTYPE GetBase(REFIID riid, ISampleBase** base) = 0;
};

// --- GUID とプロパティキー ---
EXTERN_C const GUID DECLSPEC_SELECTANY SAMPLE_GUID =
    { 0x01234567, 0x89ab, 0xcdef, { 0x01, 0x23, 0x45, 0x67, 0x89, 0xab, 0xcd, 0xef } };
EXTERN_C const PROPERTYKEY DECLSPEC_SELECTANY SAMPLE_KEY =
    { { 0x01234567, 0x89ab, 0xcdef, { 0x01, 0x23, 0x45, 0x67, 0x89, 0xab, 0xcd, 0xef } }, 12 };
