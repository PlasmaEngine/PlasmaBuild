// Plasma Build System - Unit Tests
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using System.IO.Compression;
using PlasmaBuild.Core.Packaging;
using PlasmaBuild.Platforms;
using PlasmaBuild.Platforms.Android;

namespace PlasmaBuild.Core.Tests;

[Collection(PlatformRegistryCollection.Name)]
public sealed class AndroidPackagingTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"PlasmaBuildAndroidTests-{Guid.NewGuid():N}");
    private readonly Dictionary<string, string> _environment = new(StringComparer.Ordinal);

    public AndroidPackagingTests()
    {
        Directory.CreateDirectory(_root);
        _environment["ANDROID_USER_HOME"] = Path.Combine(_root, "user-android");
    }

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private string? GetEnvironment(string name) => _environment.GetValueOrDefault(name);

    [Fact]
    public void Options_Defaults_DescribeADebuggableApkSignedWithTheDebugKey()
    {
        var target = CreateTarget(BuildConfiguration.Development);
        target.Packaging.Get<AndroidPackageSettings>();

        var options = AndroidPackageOptions.Resolve(target, target.BuildContext, GetEnvironment);

        options.PackageName.Should().Be("com.example.game");
        options.AppLabel.Should().Be("Game");
        options.Format.Should().Be(AndroidPackageFormat.Apk);
        options.Debuggable.Should().BeTrue();
        options.MinSdkVersion.Should().Be(AndroidNdkToolchain.DefaultApiLevel);
        options.NativeLibraryName.Should().Be("Game");
        options.NativeLibraryFileName.Should().Be("libGame.so");
        options.Abi.Should().Be("arm64-v8a");
        options.StripMode.Should().Be("--strip-debug");
        options.PackagePath.Should().Be(Path.Combine(_root, "Binaries", "Android_Development", "Game.apk"));
        options.SigningKey!.IsDebugKey.Should().BeTrue();
        options.SigningKey.KeystorePath.Should().Be(Path.Combine(_root, "user-android", "debug.keystore"));
        options.Validate().Should().BeNull();
    }

    [Fact]
    public void Options_MinSdkVersion_FollowsTheTargetsCompiledApiLevelUnlessPackagingOverridesIt()
    {
        var target = CreateTarget(BuildConfiguration.Development);
        target.AndroidMinSdkVersion = 31;
        var android = target.Packaging.Get<AndroidPackageSettings>();

        AndroidPackageOptions.Resolve(target, target.BuildContext, GetEnvironment).MinSdkVersion.Should().Be(31);

        android.MinSdkVersion = 33;
        AndroidPackageOptions.Resolve(target, target.BuildContext, GetEnvironment).MinSdkVersion.Should().Be(33);
    }

    [Fact]
    public void Options_Shipping_IsAnAppBundleThatNeedsAReleaseKeyAndApplicationId()
    {
        var target = CreateTarget(BuildConfiguration.Shipping);

        var options = AndroidPackageOptions.Resolve(target, target.BuildContext, GetEnvironment);

        options.Format.Should().Be(AndroidPackageFormat.AppBundle);
        options.Debuggable.Should().BeFalse();
        options.StripMode.Should().Be("--strip-unneeded");
        options.PackagePath.Should().EndWith("Game.aab");
        options.SigningKey.Should().BeNull();
        var problems = options.Validate();
        problems.Should().Contain("release key").And.Contain(AndroidPackageEnvironment.Keystore).And.Contain("Packaging.ApplicationId");
    }

    [Fact]
    public void Options_EnvironmentOverridesSigningAndFormat()
    {
        var keystore = Path.Combine(_root, "release.keystore");
        File.WriteAllText(keystore, "key");
        _environment[AndroidPackageEnvironment.Keystore] = keystore;
        _environment[AndroidPackageEnvironment.KeyAlias] = "upload";
        _environment[AndroidPackageEnvironment.KeystorePassword] = "env:STORE_SECRET";
        _environment[AndroidPackageEnvironment.Format] = "aab";
        var target = CreateTarget(BuildConfiguration.Development);
        target.Packaging.ApplicationId = "com.studio.game";
        var settings = target.Packaging.Get<AndroidPackageSettings>();
        settings.KeystorePath = "ignored.keystore";
        settings.KeyAlias = "ignored";

        var options = AndroidPackageOptions.Resolve(target, target.BuildContext, GetEnvironment);

        options.Format.Should().Be(AndroidPackageFormat.AppBundle);
        options.SigningKey!.IsDebugKey.Should().BeFalse();
        options.SigningKey.KeystorePath.Should().Be(keystore);
        options.SigningKey.KeyAlias.Should().Be("upload");
        options.Validate().Should().BeNull();
    }

    [Theory]
    [InlineData("com.studio.game", true)]
    [InlineData("com.studio.game_2", true)]
    [InlineData("game", false)]
    [InlineData("com.2studio.game", false)]
    [InlineData("com..game", false)]
    [InlineData("com.studio-game.x", false)]
    public void IsValidPackageName_FollowsAndroidRules(string name, bool expected)
    {
        AndroidPackageOptions.IsValidPackageName(name).Should().Be(expected);
    }

    [Fact]
    public void ResolvePassword_SupportsPassEnvFileAndPlainForms()
    {
        var file = Path.Combine(_root, "password.txt");
        File.WriteAllText(file, "from-file\nignored");
        _environment["SECRET"] = "from-env";

        AndroidSigningKey.ResolvePassword("pass:plain", GetEnvironment).Should().Be("plain");
        AndroidSigningKey.ResolvePassword("env:SECRET", GetEnvironment).Should().Be("from-env");
        AndroidSigningKey.ResolvePassword($"file:{file}", GetEnvironment).Should().Be("from-file");
        AndroidSigningKey.ResolvePassword("raw", GetEnvironment).Should().Be("raw");
        var missing = () => AndroidSigningKey.ResolvePassword("env:MISSING", GetEnvironment);
        missing.Should().Throw<InvalidOperationException>().WithMessage("*MISSING*");
    }

    [Fact]
    public void Manifest_Default_DescribesANativeActivityWithEscapedValues()
    {
        var target = CreateTarget(BuildConfiguration.Development);
        target.Packaging.DisplayName = "Tom & \"Jerry\"";
        target.Packaging.VersionCode = 42;
        target.Packaging.Version = "2.1";
        target.Packaging.Get<AndroidPackageSettings>().Orientation = "landscape";

        var manifest = AndroidManifestWriter.CreateManifest(AndroidPackageOptions.Resolve(target, target.BuildContext, GetEnvironment));

        manifest.Should().Contain("package=\"com.example.game\"")
            .And.Contain("android:versionCode=\"42\"")
            .And.Contain("android:versionName=\"2.1\"")
            .And.Contain("android:label=\"Tom &amp; &quot;Jerry&quot;\"")
            .And.Contain("android:name=\"android.app.NativeActivity\"")
            .And.Contain("android:value=\"Game\"")
            .And.Contain("android:screenOrientation=\"landscape\"")
            .And.Contain("android:debuggable=\"true\"")
            .And.Contain("android:hasCode=\"false\"")
            .And.NotContain("${");
    }

    [Fact]
    public void Manifest_Template_ReplacesStandardAndCustomPlaceholders()
    {
        var template = Path.Combine(_root, "AndroidManifest.xml");
        File.WriteAllText(template, "<manifest package=\"${PACKAGE_NAME}\" min=\"${MIN_SDK_VERSION}\" extra=\"${STUDIO_VALUE}\" />");
        var target = CreateTarget(BuildConfiguration.Development);
        var settings = target.Packaging.Get<AndroidPackageSettings>();
        settings.ManifestTemplate = "AndroidManifest.xml";
        settings.MinSdkVersion = 31;
        settings.TemplateValues["STUDIO_VALUE"] = "a<b";

        var manifest = AndroidManifestWriter.CreateManifest(AndroidPackageOptions.Resolve(target, target.BuildContext, GetEnvironment));

        manifest.Should().Be("<manifest package=\"com.example.game\" min=\"31\" extra=\"a&lt;b\" />");
    }

    [Fact]
    public void ValueResource_EscapesStringResourceValues()
    {
        var target = CreateTarget(BuildConfiguration.Development);
        target.Packaging.DisplayName = "@It's";

        var text = AndroidManifestWriter.ApplyToValueResource(
            "<string name=\"app_name\">${APP_LABEL}</string>",
            AndroidPackageOptions.Resolve(target, target.BuildContext, GetEnvironment));

        text.Should().Be("<string name=\"app_name\">\\@It\\&apos;s</string>");
    }

    [Fact]
    public void Packager_TargetsThatDoNotOptIn_AreNotPackaged()
    {
        var packager = new AndroidPackager(new FakeAndroidTools(), GetEnvironment);
        var plain = CreateTarget(BuildConfiguration.Development);
        var disabled = CreateTarget(BuildConfiguration.Development);
        disabled.Packaging.Get<AndroidPackageSettings>();
        disabled.Packaging.Enabled = false;

        packager.CreatePackageSteps(CreateRequest(plain)).Should().BeEmpty();
        packager.CreatePackageSteps(CreateRequest(disabled)).Should().BeEmpty();
    }

    [Fact]
    public void Packager_ExecutableTarget_IsRejected()
    {
        var target = CreateTarget(BuildConfiguration.Development);
        target.Type = TargetType.Executable;
        target.Packaging.Enabled = true;
        var packager = new AndroidPackager(new FakeAndroidTools(), GetEnvironment);

        var create = () => packager.CreatePackageSteps(CreateRequest(target)).ToList();

        create.Should().Throw<InvalidOperationException>().WithMessage("*shared library*");
    }

    [Fact]
    public void Packager_DeclaresLibrariesDataResourcesAndKeystoreAsInputs()
    {
        var sdk = CreateFakeAndroidSdk();
        var target = CreateTarget(BuildConfiguration.Development);
        var settings = target.Packaging.Get<AndroidPackageSettings>();
        settings.ResourceDirectory = "Resources";
        WriteFile("Resources/values/strings.xml", "<resources/>");
        WriteFile("Data/levels/one.level", "one");
        WriteFile("ThirdParty/libVendor.so", "vendor");
        WriteFile("ThirdParty/license.txt", "license");
        WriteFile("user-android/debug.keystore", "debug");
        target.Packaging.DataDirectories.Add("Data");
        target.Packaging.RuntimeFiles.Add("ThirdParty/libVendor.so");
        target.Packaging.RuntimeFiles.Add("ThirdParty/license.txt");
        var packager = new AndroidPackager(new FakeAndroidTools(), GetEnvironment);

        var step = packager.CreatePackageSteps(CreateRequest(target, sdk.Sysroot)).Should().ContainSingle().Subject;

        step.Description.Should().Be("Package Android APK Game.apk");
        step.Command.Should().StartWith("managed:android-package:Game:");
        step.Outputs.Should().Equal(Path.Combine(_root, "Binaries", "Android_Development", "Game.apk"));
        step.Inputs.Should().Contain(
        [
            PrimaryOutput,
            sdk.CxxRuntime,
            Path.Combine(_root, "ThirdParty", "libVendor.so"),
            Path.Combine(_root, "ThirdParty", "license.txt"),
            Path.Combine(_root, "Data", "levels", "one.level"),
            Path.Combine(_root, "Resources", "values", "strings.xml"),
            Path.Combine(_root, "user-android", "debug.keystore")
        ]);
        step.ManagedAction.Should().NotBeNull();
    }

    [Fact]
    public void Packager_CommandChangesWithPackageSettings()
    {
        var packager = new AndroidPackager(new FakeAndroidTools(), GetEnvironment);
        var first = CreateTarget(BuildConfiguration.Development);
        first.Packaging.Get<AndroidPackageSettings>();
        var second = CreateTarget(BuildConfiguration.Development);
        second.Packaging.Get<AndroidPackageSettings>();
        second.Packaging.VersionCode = 2;

        packager.CreatePackageSteps(CreateRequest(first)).Single().Command.Should()
            .NotBe(packager.CreatePackageSteps(CreateRequest(second)).Single().Command);
    }

    [Fact]
    public void BuiltInPlatformExtensions_ProvideTheAndroidPackager()
    {
        PlatformFactory.GetPackagers(TargetPlatform.Android).Should().ContainSingle(packager => packager is AndroidPackager);
        PlatformFactory.GetPackagers(TargetPlatform.Linux).Should().NotContain(packager => packager is AndroidPackager);
    }

    [Fact]
    public async Task Builder_Apk_StagesLibrariesSignsWithAGeneratedDebugKeyAndAlignsFor16KbPages()
    {
        var sdk = CreateFakeAndroidSdk();
        var tools = new FakeAndroidTools();
        var target = CreateTarget(BuildConfiguration.Development);
        target.Packaging.Get<AndroidPackageSettings>().ResourceDirectory = "Resources";
        target.Packaging.DisplayName = "My Game";
        WriteFile("Resources/values/strings.xml", "<resources><string name=\"app_name\">${APP_LABEL}</string></resources>");
        WriteFile("Data/one.level", "level data");
        target.Packaging.DataDirectories.Add("Data");
        WriteFile("Binaries/Android_Development/Game.so", "native code");

        var result = await RunPackageStepAsync(target, tools, sdk.Sysroot);

        result.Success.Should().BeTrue(result.StandardError);
        var apk = Path.Combine(_root, "Binaries", "Android_Development", "Game.apk");
        using (var package = ZipFile.OpenRead(apk))
        {
            package.Entries.Select(entry => entry.FullName).Should().Contain(
            [
                "AndroidManifest.xml",
                "lib/arm64-v8a/libGame.so",
                "lib/arm64-v8a/libc++_shared.so",
                "assets/one.level"
            ]);
            package.GetEntry("lib/arm64-v8a/libGame.so")!.CompressedLength.Should().Be(package.GetEntry("lib/arm64-v8a/libGame.so")!.Length);
        }

        tools.Calls.Select(call => call.Tool).Should().ContainInOrder(
            "llvm-strip", "aapt2", "keytool", "aapt2", "zipalign", "apksigner", "apksigner");
        tools.Arguments("keytool").Should().Contain(["-alias", "androiddebugkey", "-storetype", "PKCS12"]);
        File.Exists(Path.Combine(_root, "user-android", "debug.keystore")).Should().BeTrue();
        tools.Arguments("aapt2", 1).Should().Contain(["link", "-I", sdk.AndroidJar, "--manifest"]);
        tools.Arguments("zipalign").Should().StartWith(["-f", "-P", "16", "4"]);
        var sign = tools.Calls.First(call => call.Tool == "apksigner");
        sign.Arguments.Should().ContainInOrder("sign", "--ks", Path.Combine(_root, "user-android", "debug.keystore"),
            "--ks-key-alias", "androiddebugkey", "--ks-pass", "env:PLASMABUILD_ANDROID_SIGNING_STORE_PASS");
        sign.Environment["PLASMABUILD_ANDROID_SIGNING_STORE_PASS"].Should().Be("android");
        sign.Environment["JAVA_HOME"].Should().Be(sdk.JavaHome);
        File.ReadAllText(Path.Combine(_root, "Intermediate", "Android", "Game", "AndroidManifest.xml"))
            .Should().Contain("package=\"com.example.game\"");
        File.ReadAllText(Path.Combine(_root, "Intermediate", "Android", "Game", "res", "values", "strings.xml"))
            .Should().Contain(">My Game<");
    }

    [Fact]
    public async Task Builder_AppBundle_BuildsWithBundletoolAndSignsWithJarsignerWithoutPasswordsOnTheCommandLine()
    {
        var sdk = CreateFakeAndroidSdk();
        var tools = new FakeAndroidTools();
        WriteFile("release.keystore", "release");
        WriteFile("bundletool.jar", "jar");
        WriteFile("Binaries/Android_Shipping/Game.so", "native code");
        _environment["RELEASE_PASSWORD"] = "top-secret-password";
        var target = CreateTarget(BuildConfiguration.Shipping);
        target.Packaging.ApplicationId = "com.studio.game";
        var settings = target.Packaging.Get<AndroidPackageSettings>();
        settings.KeystorePath = "release.keystore";
        settings.KeyAlias = "upload";
        settings.KeystorePassword = "env:RELEASE_PASSWORD";
        settings.BundletoolPath = "bundletool.jar";

        var result = await RunPackageStepAsync(target, tools, sdk.Sysroot);

        result.Success.Should().BeTrue(result.StandardError);
        File.Exists(Path.Combine(_root, "Binaries", "Android_Shipping", "Game.aab")).Should().BeTrue();
        tools.Arguments("aapt2").Should().Contain("--proto-format");
        tools.Arguments("java").Should().Contain(["-jar", Path.Combine(_root, "bundletool.jar"), "build-bundle", "--overwrite"]);
        var jarsigner = tools.Calls.First(call => call.Tool == "jarsigner");
        jarsigner.Arguments.Should().ContainInOrder("-keystore", Path.Combine(_root, "release.keystore"),
            "-storepass:env", "PLASMABUILD_ANDROID_SIGNING_STORE_PASS");
        jarsigner.Arguments[^1].Should().Be("upload");
        jarsigner.Environment["PLASMABUILD_ANDROID_SIGNING_STORE_PASS"].Should().Be("top-secret-password");
        jarsigner.Environment["PLASMABUILD_ANDROID_SIGNING_KEY_PASS"].Should().Be("top-secret-password");
        tools.Calls.SelectMany(call => call.Arguments).Should().NotContain(argument => argument.Contains("top-secret-password"));
        result.StandardOutput.Should().NotContain("top-secret-password");
        tools.Calls.Should().NotContain(call => call.Tool == "keytool");
    }

    [Fact]
    public async Task Builder_FailedSigning_LeavesNoPackageAndRedactsSecrets()
    {
        var sdk = CreateFakeAndroidSdk();
        var tools = new FakeAndroidTools { FailingTool = "apksigner", FailureOutput = "bad password top-secret-password" };
        WriteFile("release.keystore", "release");
        WriteFile("Binaries/Android_Development/Game.so", "native code");
        WriteFile("Binaries/Android_Development/Game.apk", "stale package");
        var target = CreateTarget(BuildConfiguration.Development);
        var settings = target.Packaging.Get<AndroidPackageSettings>();
        settings.KeystorePath = "release.keystore";
        settings.KeystorePassword = "pass:top-secret-password";

        var result = await RunPackageStepAsync(target, tools, sdk.Sysroot);

        result.Success.Should().BeFalse();
        result.StandardError.Should().Contain("<redacted>").And.NotContain("top-secret-password");
        File.Exists(Path.Combine(_root, "Binaries", "Android_Development", "Game.apk")).Should().BeFalse();
    }

    [Fact]
    public async Task Builder_MissingReleaseKey_FailsBeforeRunningTools()
    {
        var sdk = CreateFakeAndroidSdk();
        var tools = new FakeAndroidTools();
        WriteFile("Binaries/Android_Shipping/Game.so", "native code");
        var target = CreateTarget(BuildConfiguration.Shipping);
        target.Packaging.ApplicationId = "com.studio.game";
        target.Packaging.Get<AndroidPackageSettings>();

        var result = await RunPackageStepAsync(target, tools, sdk.Sysroot);

        result.Success.Should().BeFalse();
        result.StandardError.Should().Contain("release key");
        tools.Calls.Should().BeEmpty();
    }

    [Fact]
    public async Task Builder_MissingSdk_ReportsHowToInstallIt()
    {
        var sdk = CreateFakeAndroidSdk();
        Directory.Delete(Path.Combine(sdk.Root, "build-tools", "35.0.0"), recursive: true);
        Directory.CreateDirectory(Path.Combine(sdk.Root, "build-tools", "34.0.0"));
        WriteFile("Binaries/Android_Development/Game.so", "native code");
        var target = CreateTarget(BuildConfiguration.Development);
        target.Packaging.Get<AndroidPackageSettings>();

        var result = await RunPackageStepAsync(target, new FakeAndroidTools(), sdk.Sysroot);

        result.Success.Should().BeFalse();
        result.StandardError.Should().Contain("build-tools 35.0.0 or newer").And.Contain("sdkmanager");
    }

    [AndroidSdkFact]
    public async Task Integration_RealSdk_BuildsAndVerifiesASignedApk()
    {
        var target = CreateTarget(BuildConfiguration.Development);
        var settings = target.Packaging.Get<AndroidPackageSettings>();
        settings.TargetSdkVersion = 29;
        target.Packaging.DataDirectories.Add("Data");
        WriteFile("Data/hello.txt", "hello from the data folder");
        WriteFile("Binaries/Android_Development/Game.so", "not a real ELF file, which the packaging tools don't inspect");
        var environment = RealEnvironment();

        var result = await RunPackageStepAsync(target, new AndroidProcessRunner(), sysroot: null, environment);

        result.Success.Should().BeTrue(result.StandardError);
        using var package = ZipFile.OpenRead(Path.Combine(_root, "Binaries", "Android_Development", "Game.apk"));
        package.Entries.Select(entry => entry.FullName).Should().Contain(["lib/arm64-v8a/libGame.so", "assets/hello.txt"]);
        package.Entries.Should().Contain(entry => entry.FullName.StartsWith("META-INF/", StringComparison.Ordinal) ||
            entry.FullName == "AndroidManifest.xml");
    }

    [AndroidSdkFact(RequiresBundletool = true)]
    public async Task Integration_RealSdk_BuildsASignedAppBundle()
    {
        var environment = RealEnvironment();
        var jdk = AndroidJdk.Discover(environment);
        var keystore = Path.Combine(_root, "release.keystore");
        var keytool = await new AndroidProcessRunner().RunAsync(jdk.Keytool,
            ["-genkeypair", "-keystore", keystore, "-storetype", "PKCS12", "-storepass", "release-secret", "-keypass", "release-secret",
             "-alias", "upload", "-keyalg", "RSA", "-keysize", "2048", "-validity", "1", "-dname", "CN=Test"], _root);
        keytool.ExitCode.Should().Be(0, keytool.Output);
        var target = CreateTarget(BuildConfiguration.Shipping);
        target.Packaging.ApplicationId = "com.plasmabuild.integrationtest";
        var settings = target.Packaging.Get<AndroidPackageSettings>();
        settings.TargetSdkVersion = 29;
        settings.KeystorePath = keystore;
        settings.KeyAlias = "upload";
        settings.KeystorePassword = "pass:release-secret";
        WriteFile("Binaries/Android_Shipping/Game.so", "not a real ELF file");

        var result = await RunPackageStepAsync(target, new AndroidProcessRunner(), sysroot: null, environment);

        result.Success.Should().BeTrue(result.StandardError);
        result.StandardOutput.Should().NotContain("release-secret");
        using var bundle = ZipFile.OpenRead(Path.Combine(_root, "Binaries", "Android_Shipping", "Game.aab"));
        bundle.Entries.Select(entry => entry.FullName).Should().Contain(["base/manifest/AndroidManifest.xml", "base/lib/arm64-v8a/libGame.so"]);
    }

    private Func<string, string?> RealEnvironment() => name =>
        name == "ANDROID_USER_HOME" ? Path.Combine(_root, "user-android") : Environment.GetEnvironmentVariable(name);

    private string PrimaryOutput => Path.Combine(_root, "Binaries", "Android_Development", "Game.so");

    private async Task<BuildStepResult> RunPackageStepAsync(
        GameTarget target,
        IAndroidToolRunner tools,
        string? sysroot,
        Func<string, string?>? environment = null)
    {
        var packager = new AndroidPackager(tools, environment ?? GetEnvironment);
        var step = packager.CreatePackageSteps(CreateRequest(target, sysroot)).Single();
        return await step.ManagedAction!(
            new BuildStepContext { WorkingDirectory = _root, Environment = new Dictionary<string, string>() },
            CancellationToken.None);
    }

    private PackageRequest CreateRequest(GameTarget target, string? sysroot = null)
    {
        var toolchain = new Mock<IToolchain>();
        toolchain.SetupGet(value => value.SysrootPath).Returns(sysroot);
        var context = target.BuildContext;
        return new PackageRequest
        {
            Target = target,
            Context = context,
            Toolchain = toolchain.Object,
            PrimaryOutput = Path.Combine(context.OutputDirectory, "Game.so")
        };
    }

    private GameTarget CreateTarget(BuildConfiguration configuration) => new(new BuildContext
    {
        Platform = TargetPlatform.Android,
        Architecture = TargetArchitecture.ARM64,
        Configuration = configuration,
        ProjectRoot = _root,
        IntermediateDirectory = Path.Combine(_root, "Intermediate"),
        OutputDirectory = Path.Combine(_root, "Binaries", $"Android_{configuration}")
    })
    {
        Type = TargetType.SharedLibrary
    };

    private void WriteFile(string relativePath, string content)
    {
        var path = Path.Combine(_root, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    private FakeSdk CreateFakeAndroidSdk()
    {
        static string Exe(string name) => OperatingSystem.IsWindows() ? name + ".exe" : name;
        var root = Path.Combine(_root, "sdk");
        var buildTools = Path.Combine(root, "build-tools", "35.0.0");
        WriteFile(Path.Combine("sdk", "build-tools", "35.0.0", Exe("aapt2")), "");
        WriteFile(Path.Combine("sdk", "build-tools", "35.0.0", Exe("zipalign")), "");
        WriteFile(Path.Combine("sdk", "build-tools", "35.0.0", OperatingSystem.IsWindows() ? "apksigner.bat" : "apksigner"), "");
        WriteFile(Path.Combine("sdk", "platforms", "android-36", "android.jar"), "");
        WriteFile(Path.Combine("sdk", "platform-tools", Exe("adb")), "");
        foreach (var tool in new[] { "java", "keytool", "jarsigner" })
        {
            WriteFile(Path.Combine("jdk", "bin", Exe(tool)), "");
        }

        var prebuilt = Path.Combine("ndk", "toolchains", "llvm", "prebuilt", "host");
        WriteFile(Path.Combine(prebuilt, "sysroot", "usr", "lib", "aarch64-linux-android", "libc++_shared.so"), "c++ runtime");
        WriteFile(Path.Combine(prebuilt, "bin", Exe("llvm-strip")), "");
        _environment["ANDROID_HOME"] = root;
        _environment["JAVA_HOME"] = Path.Combine(_root, "jdk");
        return new FakeSdk(
            root,
            Path.Combine(_root, prebuilt, "sysroot"),
            Path.Combine(_root, prebuilt, "sysroot", "usr", "lib", "aarch64-linux-android", "libc++_shared.so"),
            Path.Combine(root, "platforms", "android-36", "android.jar"),
            Path.Combine(_root, "jdk"));
    }

    private sealed record FakeSdk(string Root, string Sysroot, string CxxRuntime, string AndroidJar, string JavaHome);

    public sealed class GameTarget(BuildContext context) : TargetRules(context)
    {
        public BuildContext BuildContext => Context;
    }

    /// <summary>
    /// Records tool runs and fakes their outputs.
    /// </summary>
    private sealed class FakeAndroidTools : IAndroidToolRunner
    {
        public List<(string Tool, IReadOnlyList<string> Arguments, IReadOnlyDictionary<string, string> Environment)> Calls { get; } = [];
        public string? FailingTool { get; init; }
        public string FailureOutput { get; init; } = "failed";

        public IReadOnlyList<string> Arguments(string tool, int index = 0) =>
            Calls.Where(call => call.Tool == tool).ElementAt(index).Arguments;

        public Task<AndroidToolResult> RunAsync(
            string executable,
            IReadOnlyList<string> arguments,
            string workingDirectory,
            IReadOnlyDictionary<string, string>? environment = null,
            Action<string>? onLine = null,
            CancellationToken ct = default)
        {
            var tool = Path.GetFileNameWithoutExtension(executable);
            Calls.Add((tool, arguments.ToList(), environment ?? new Dictionary<string, string>()));
            if (tool == FailingTool)
            {
                return Task.FromResult(new AndroidToolResult(1, FailureOutput));
            }

            string After(string option) => arguments[arguments.ToList().IndexOf(option) + 1];
            string Prefixed(string prefix) => arguments.Single(argument => argument.StartsWith(prefix, StringComparison.Ordinal))[prefix.Length..];
            switch (tool)
            {
                case "aapt2" when arguments[0] == "compile":
                    WriteZip(After("-o"), "values_strings.arsc.flat");
                    break;
                case "aapt2":
                    WriteZip(After("-o"), "AndroidManifest.xml", arguments.Contains("--proto-format") ? "resources.pb" : "resources.arsc");
                    break;
                case "zipalign" when arguments[0] != "-c":
                    File.Copy(arguments[^2], arguments[^1], overwrite: true);
                    break;
                case "llvm-strip":
                    File.Copy(arguments[^1], After("-o"), overwrite: true);
                    break;
                case "keytool":
                    File.WriteAllText(After("-keystore"), "generated debug key");
                    break;
                case "java" when arguments.Contains("build-bundle"):
                    WriteZip(Prefixed("--output="), "base/manifest/AndroidManifest.xml");
                    break;
                case "jarsigner" when arguments.Contains("-signedjar"):
                    File.Copy(arguments[^2], After("-signedjar"), overwrite: true);
                    using (var zip = ZipFile.Open(After("-signedjar"), ZipArchiveMode.Update))
                    {
                        zip.CreateEntry("META-INF/UPLOAD.RSA");
                    }

                    break;
            }

            return Task.FromResult(new AndroidToolResult(0, $"{tool} ok"));
        }

        private static void WriteZip(string path, params string[] entries)
        {
            if (File.Exists(path)) File.Delete(path);
            using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
            foreach (var entry in entries)
            {
                using var writer = new StreamWriter(zip.CreateEntry(entry).Open());
                writer.Write(entry);
            }
        }
    }
}

/// <summary>
/// A test that runs only where an Android SDK (with build-tools 35 or newer and a platform) and a JDK are
/// installed, and optionally the pinned bundletool.
/// </summary>
public sealed class AndroidSdkFactAttribute : FactAttribute
{
    public AndroidSdkFactAttribute()
    {
        Skip = GetMissingRequirement(requiresBundletool: false);
    }

    /// <summary>
    /// Whether bundletool must be available: <c>PLASMABUILD_ANDROID_BUNDLETOOL</c>, or the pinned jar already
    /// downloaded. Tests never download it.
    /// </summary>
    public bool RequiresBundletool
    {
        get => false;
        init => Skip = GetMissingRequirement(value);
    }

    private static string? GetMissingRequirement(bool requiresBundletool)
    {
        try
        {
            var root = AndroidSdkTools.FindSdkRoot() ?? throw new AndroidToolNotFoundException("no Android SDK");
            AndroidSdkTools.Discover(root, 29);
            AndroidJdk.Discover();
        }
        catch (AndroidToolNotFoundException exception)
        {
            return $"Android SDK integration test: {exception.Message}";
        }

        if (requiresBundletool &&
            !File.Exists(Environment.GetEnvironmentVariable(AndroidPackageEnvironment.Bundletool) ?? "") &&
            !AndroidBundletool.HasPinnedHash(AndroidBundletool.DefaultJarPath))
        {
            return $"Android SDK integration test: set {AndroidPackageEnvironment.Bundletool} to a bundletool jar.";
        }

        return null;
    }
}
