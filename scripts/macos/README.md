# XIVLauncherCN 的 macOS 构建与分发

工作流位于 [.github/workflows/macos.yml](../../.github/workflows/macos.yml)。它在 Apple Silicon 上用 .NET 10 Native AOT 发布 Avalonia 项目，保留供 Wine 使用的 win-x64 FfxivArgLauncher。Wine 仍由启动器管理。

## 如何运行

- 目标为 `avalonia-migration` 或 `CN` 的 PR 自动生成 ad hoc 签名的测试 DMG。它没有 Apple 公证，Gatekeeper 可能阻止运行。
- 推送到上述分支或推送包含此工作流的 tag 时，默认生成相同的测试包。设置仓库变量 `MACOS_SIGNING=true` 后，这些 push 会改走正式签名流程。PR 始终只构建测试包。
- 工作流进入默认分支 `CN` 后，可以在 Actions → macOS DMG → Run workflow 选择上述分支或 tag，勾选 sign 即可单次签名。手动运行不会公开发布。
- 在 Actions 运行详情下载 `macos-arm64-adhoc` 或 `macos-arm64-notarized`。解压后在该目录运行 `shasum -a 256 -c *.sha256`。签名任务使用的 `macos-signing-input` 是中间产物。

## 正式签名

在 Settings → Environments 创建 `macos-signing`。建议限制允许部署的分支和发布标签，配置 required reviewers，并在批准前检查对应提交。把下列值放进该环境的 Secrets。不要提交证书、私钥或密码。

| Secret | 内容 |
| --- | --- |
| `MACOS_CERTIFICATE_BASE64` | 从钥匙串访问的“我的证书”导出含私钥的 Developer ID Application 证书，运行 `base64 -i DeveloperID.p12 \| pbcopy` 后粘贴 |
| `MACOS_CERTIFICATE_PASSWORD` | 导出 .p12 所用的非空密码 |
| `APPLE_ID` | 有公证权限的 Apple 账号邮箱 |
| `APPLE_TEAM_ID` | 与证书一致的开发者团队 ID |
| `APPLE_APP_PASSWORD` | 在 Apple 账号中生成的 App 专用密码 |

在 Settings → Secrets and variables → Actions → Variables 设置仓库变量。首次测试可以只启用 `MACOS_SIGNING`，随后向 `avalonia-migration` 推送一次。核对 [build.sh](build.sh) 的 bundle ID（默认 `com.ottercorp.xivlaunchercn`）是否与以前的手工包一致。

签名任务在独立 runner 的临时钥匙串中导入证书，先签名原生依赖和 app，再提交压缩的 app 公证。通过后给 app 装订票据，制作含 Applications 快捷方式的 DMG，再签名、公证和装订 DMG。任一步失败都会中止，不会自动降级发布。公证拒绝时查看任务日志中的 Apple 返回信息。

## 可选的 GitHub Release 附件

同时设置仓库变量 `MACOS_SIGNING=true` 和 `MACOS_RELEASE=true` 后，推送 tag 会将公证后的 DMG 和 SHA-256 文件追加到 Windows CI 创建的同名 Release。最多等待 20 分钟，不覆盖同名附件。若 Release 尚未生成，可在创建后重跑失败的 release 任务。此流程不会更新 Windows 的 S3 feed。
