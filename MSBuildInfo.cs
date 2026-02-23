using Microsoft.Build.Construction;
using Microsoft.Build.Evaluation;
using Microsoft.Build.Locator;
using System.Diagnostics;

/// <summary>
/// MSBuild情報取得クラス
/// </summary>
/// <remarks>
/// 下記のNuGetパッケージで動作確認を行っています。
/// Microsoft.Build 15.9.30 ※ExcludeAssets=runtimeを設定すること
/// Microsoft.Build.Locator 1.11.2
/// System.Configuration.ConfigurationManager 10.0.1
/// </remarks>
public static class MSBuildInfo
{
    private static bool _isInitialized = false;

    /// <summary>
    /// C++のデフォルトインクルードディレクトリ
    /// </summary>
    public static string[] DefaultCppIncludeDirs
    {
        get
        {
            if (_defaultCppIncludePaths != null)
                return _defaultCppIncludePaths;

            Initialize();
            _defaultCppIncludePaths = InternalGetCppIncludePaths();
            return _defaultCppIncludePaths;
        }
    }
    private static string[]? _defaultCppIncludePaths;

    /// <summary>
    /// 指定したヘッダファイルの絶対パスを検索して返す。
    /// 見つからない場合は string.Empty を返す。
    /// </summary>
    public static string FindHeaderPath(string headerFileName)
    {
        if (string.IsNullOrWhiteSpace(headerFileName))
            return string.Empty;

        // include パス一覧を取得
        var includeDirs = DefaultCppIncludeDirs;
        foreach (var dir in includeDirs)
        {
            try
            {
                var fullPath = Path.Combine(dir, headerFileName);
                if (File.Exists(fullPath))
                    return fullPath;
            }
            catch
            {
                // アクセス不可ディレクトリなどは無視
            }
        }

        return string.Empty;
    }


    private static void Initialize()
    {
        if (_isInitialized)
            return;

        // vswhere を使って MSBuild.exe そのものの場所を検索して特定する
        var msbuildExePath = FindMSBuildExeWithVsWhere();

        // MSBuild.exe があるディレクトリを登録する
        var msbuildDirectory = Path.GetDirectoryName(msbuildExePath)!;
        MSBuildLocator.RegisterMSBuildPath(msbuildDirectory);

        _isInitialized = true;
    }

    /// <summary>
    /// vswhere を使用して、インストールされている MSBuild.exe のフルパスを探します。
    /// </summary>
    private static string FindMSBuildExeWithVsWhere()
    {
        string vswherePath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            @"Microsoft Visual Studio\Installer\vswhere.exe");

        if (!File.Exists(vswherePath))
            throw new FileNotFoundException($"vswhere.exeが見つかりませんでした。", vswherePath);

        // -find オプションを使用して MSBuild.exe を直接検索させる
        // これにより "Current" や "15.0" といったバージョン固有のパスを自動解決できる
        var startInfo = new ProcessStartInfo
        {
            FileName = vswherePath,
            Arguments = "-latest -requires Microsoft.Component.MSBuild -find MSBuild\\**\\Bin\\MSBuild.exe",
            UseShellExecute = false,
            RedirectStandardOutput = true,
            CreateNoWindow = true
        };

        var msbuildPath = "";
        try
        {
            using var process = Process.Start(startInfo);
            using var reader = process?.StandardOutput;
            msbuildPath = reader != null ? reader.ReadLine()?.Trim() : null;
        }
        catch
        {
        }

        if (string.IsNullOrEmpty(msbuildPath) || !File.Exists(msbuildPath))
            throw new FileNotFoundException($"MSBuild.exeが見つかりませんでした。", msbuildPath);

        return msbuildPath;
    }

    private static string[] InternalGetCppIncludePaths(string platform = "x64", string configuration = "Debug")
    {
        Initialize();

        using var pc = new ProjectCollection();
        var root = ProjectRootElement.Create(pc);

        root.AddImport(@"$(VCTargetsPath)\Microsoft.Cpp.Default.props");
        root.AddImport(@"$(VCTargetsPath)\Microsoft.Cpp.props");
        root.AddImport(@"$(VCTargetsPath)\Microsoft.Cpp.targets");

        var project = new Project(root, null, null, pc);
        project.SetProperty("Platform", platform);
        project.SetProperty("Configuration", configuration);

        project.ReevaluateIfNecessary();

        return SplitPaths(project.GetPropertyValue("IncludePath"));
    }

    private static string[] SplitPaths(string rawPath)
    {
        if (string.IsNullOrWhiteSpace(rawPath))
            return Array.Empty<string>();

        return rawPath.Split(';', StringSplitOptions.RemoveEmptyEntries)
                      .Select(p => p.Trim())
                      .ToArray();
    }
}