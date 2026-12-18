# TapIsle 构建与发布

仓库为 [Sandy2157/TapIsle](https://github.com/Sandy2157/TapIsle)，Windows 和 Android 读取 [最新正式版本](https://api.github.com/repos/Sandy2157/TapIsle/releases/latest)。网页资源随 Windows 分发。仅提交代码、创建标签或保存草稿不会触发更新。

## 从干净目录构建

在 Windows 仓库根目录运行。Windows 端需要 .NET Framework 4.8 和 Visual Studio Build Tools 的 Roslyn 编译器。若未自动找到，可设置环境变量 `CSC` 指向 `MSBuild\Current\Bin\Roslyn\csc.exe`。构建用的 QRCoder 和 ZXing 已随源码提供。

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File windows\TapIsle.Win\build.ps1
powershell.exe -NoProfile -ExecutionPolicy Bypass -File tools\Test-Release.ps1
```

输出位于 `dist`。离线测试检查版本比较、附件选择、摘要核对、网页请求来源、远程应用目标和网页副本。根目录 `web/index.html` 是主文件，修改时同步 `windows/TapIsle.Win/web/index.html`。图标源文件位于 `docs/brand/tapisle.svg`，桌面编译还需要 `docs/icon.png` 和 `windows/TapIsle.Win/app.ico`。

使用 `windows\TapIsle.Win\build.ps1 -TestRules` 可额外编译并运行智能规则测试。运行 `dist\TapIsle.RuleTests.exe --live` 会启动短时测试进程并等待下一次整分钟触发。测试使用独立临时配置，无需接入手机。不要将测试 EXE 打进免安装包。

安装版使用带简体中文语言文件的 Inno Setup 7 编译 `installer/TapIsle.iss`，先完成 Windows 构建。安装器支持中文和英文。

## Android

准备 JDK 17 或兼容版本、Android SDK Platform 34 和 Build Tools 34.0.0。按实际位置设置 `JAVA_HOME` 和 `ANDROID_HOME`。可使用 Android Studio 的 SDK Manager 或项目自带的 `install-sdk.ps1`。

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File android\TapIsleAndroid\build-apk.ps1
```

- 新检出的源码默认输出 `dist/TapIsle-test.apk`。构建脚本会创建 `local-dev.keystore` 用于开发测试。此包不能覆盖安装官方版，禁止作为正式版发布。
- 正式发布时执行 `build-apk.ps1 -Release`。脚本核对 TapIsle v1.0.2 的证书，匹配后输出 `dist/TapIsle-android.apk`，不匹配则停止。请仅使用本次成功构建的文件，避免误用 dist 中的历史产物。通过 `TAPISLE_KEYSTORE` 指定仓库外的绝对路径，或沿用本机旧的 `android/TapIsleAndroid/desklink-debug.keystore`。未提供密码时由签名工具交互读取。自动化构建可由受保护的环境注入 `TAPISLE_STORE_PASS`、`TAPISLE_KEY_PASS` 和 `TAPISLE_KEY_ALIAS`。不要把它们写入仓库或日志。
- v1.0.2 更换了签名，GitHub 上的 KeyDeck v1.0.1 需卸载后重新安装。后续保留 `com.desklink.app` 和 v1.0.2 签名。使用 `apksigner verify --print-certs` 核对证书 SHA-256 为 `d75675c1f46fa68e42d74f41d74be5b167f41cb7183fbcc618735ccfebfd0a0a`。此值是公开证书指纹。签名文件及密码应另行离线备份。

## 发布检查

1. 更新 Windows 的 `Core/Protocol.cs`、`AssemblyInfo.cs`，Android 的 `Protocol.java`、`app/build.gradle` 和 `build-apk.ps1`，以及安装器和两份网页里的版本号。递增 Android versionCode。运行离线测试。
2. 免安装 ZIP 根目录应有 `TapIsle.exe`、`TapIsle.Headless.exe`、`QRCoder.dll`、`web`、`assets`、许可与说明文件。排除旧版程序、个人配置、签名材料和 SDK。
3. 在 GitHub 创建正式 Release，标签使用 `v1.1.0` 这样的数字版本。按下表命名附件，发布说明会显示在客户端。勾选为最新正式版前核对附件。

| 内容 | v1.1.0 示例 |
| --- | --- |
| Windows 安装版 | `TapIsle-v1.1.0-Setup.exe` |
| Windows 免安装版 | `TapIsle-v1.1.0.zip` |
| Android | `TapIsle-android.apk` |
| 可选的完整源码快照 | `TapIsle-v1.1.0-source.zip` |
| 文件校验值 | `SHA256.txt` |

4. 发布后匿名访问最新版本接口，检查 `tag_name`、`assets[].name`、`browser_download_url` 和 `digest`。安装版优先下载 Setup，免安装版优先下载程序 ZIP。内置 Windows 下载仅接受具有有效 SHA-256 的匹配附件。Android 选取对应的 APK，最终安装仍需用户确认。
5. 分别在旧版和当前版检查更新，并确认当前版不会重复提示。同一版本号下替换附件无法通知已安装该版本的用户。
