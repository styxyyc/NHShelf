# Android 手动 WebDAV 加密备份

入口为“我的 → 备份与恢复 → WebDAV 加密备份”。访客或演示书库会提示切换账号。隐私模式下沿用原设置限制。

使用已有 HTTPS 目录、WebDAV 用户名和应用密码。凭据只在页面会话中使用。不会使用站点凭据，也不保存 WebDAV 凭据。每次上传前单独保存新恢复码，上传只发带 If-None-Match 星号的 PUT，随机新文件名，须返回 201。服务器须支持条件创建。不会重试覆盖、删除文件或跟随重定向。

仅交换当前账号在线作品的阅读进度和本地收藏。复用 NHSF1、Rust nh_exchange、winCardV1 和 Android 书架实现。只写同账号本地数据库，不写官网，不推进局域网或双向同步基线。恢复先列出同目录 .nhbackup，输入该文件恢复码，预览变更后确认。缺少可验证书目、页数不合法、阅读版本不匹配、删除记录及其他不支持字段会跳过。Android 每个站点作品只保存一个版本的进度。请勿把这项功能当作 ZIP 漫画文件备份。

## 隔离复核

在 Windows x64 上使用 JDK 21、.NET 10 和项目现有的 Android SDK、Gradle 缓存。准备同一版本的 Windows nhshelf_core.dll 和由 Core/android/bridge.cpp 编译的宿主 nhcbz_jni.dll，放入同一个临时目录。以下命令在 Android 目录执行，环境变量 SMART_JNI 指向该目录。只在测试 JVM 中信任临时生成的回环证书，不改系统或应用证书。

```powershell
. ./qa/Prepare-WebDavTest.ps1 -CoreDll "$env:SMART_JNI/nhshelf_core.dll"
$env:Path="$env:SMART_JNI;$env:Path"
$init=Join-Path $env:NHSHELF_DAV_PROBE 'dav.gradle'
@'
allprojects {
    tasks.withType(Test).configureEach {
        systemProperty 'java.library.path', System.getenv('SMART_JNI')
        systemProperty 'javax.net.ssl.trustStore', System.getenv('NHSHELF_DAV_PROBE') + '/test.p12'
        systemProperty 'javax.net.ssl.trustStorePassword', 'synthetic'
    }
}
'@ | Set-Content $init
./gradlew.bat --offline -I $init :app:testDebugUnitTest --tests "*WebDavBackupTest" --tests "*BackupTest" --rerun-tasks
```

确认 WebDavBackupTest 的 3 项测试均执行且没有跳过。测试只使用 127.0.0.1 临时 HTTPS 服务、合成账号、临时 SQLite 和 Windows AccountBackup 实现。测试恢复码通过子进程标准输入传递，未包含在参数中。
