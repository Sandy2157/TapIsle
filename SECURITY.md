# 安全说明与私下反馈

## 连接范围

TapIsle 适用于受信任的局域网。手机与电脑之间的 TCP、HTTP 和 WebSocket 连接没有传输加密。配对码用于授权，无法防止同一网络中的流量被读取或篡改。不要在公共 Wi-Fi、端口转发或公网代理下提供服务。

- 只给自己的设备配对。保留配对验证，定期检查已连接、已配对设备和网页会话。设备丢失时撤销对应授权。仅更换配对码不会撤销旧设备。
- 远程设备可以发送按键、操作剪贴板、触发快捷键和发送文件。限制应用路径只能约束直接打开操作，无法隔离其他已授权动作。
- 网页二维码用于打开地址。App 配对二维码可能含连接凭据。请勿公开二维码、当前配对码、访问令牌、配置目录、原始日志或接收文件内容。
- 将接收目录与应用安装目录、启动目录分开。收到的文件由发送端提供，打开前确认来源和类型。

## 构建与更新

Windows 内置下载器检查 GitHub Release 的仓库路径、附件名及 SHA-256。缺少匹配摘要时可打开发布页。摘要用于核对内容一致性，无法代替发布者的独立代码签名。Windows 发布包目前没有 Authenticode 签名。Android 通过系统安装器完成更新，v1.0.2 使用新签名，旧版迁移请先阅读 README。后续版本须保留 v1.0.2 签名密钥。不要公开任何签名文件或密码。

## 报告问题

涉及隐私或安全的问题请发到 [Sandy.feedback@outlook.com](mailto:Sandy.feedback@outlook.com)，注明客户端版本、系统、影响范围和脱敏后的复现条件。公开 Issue 仅用于普通缺陷和功能建议。

For private security reports, email the maintainer with the affected version, impact and a minimal redacted description. Never attach keys, tokens, pairing codes or personal files.
