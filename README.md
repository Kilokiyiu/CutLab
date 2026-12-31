# CutLab

动画镜头卡号（Cut ID）生产管理工具 — C# + Avalonia + DDD

## 功能

- 镜头卡插卡、改号和拖动排序，磁盘文件保持原名
- 缺卡检测与插卡后缀缺漏检测
- 镜头卡项目按采用版本复制归档，旧项目仍可建目录并移动文件
- 版本标签筛选、进度台账 Excel 导出
- FFmpeg 分镜预览视频合成
- 多项目工作区、卡号缩略图预览

## 安装（Windows）

见 [安装与打包指南](docs/INSTALL.md)。

构建安装包：

```powershell
.\scripts\build-installer.ps1
```

产物位于 `dist/` 目录。

## 开发

```bash
dotnet build
dotnet test
dotnet run --project src/CutLab.App
```

## 文档

- [使用说明](docs/USER_GUIDE.md)
- [架构设计](docs/ARCHITECTURE.md)
- [安装与打包](docs/INSTALL.md)
- [命名规则](docs/NAMING_RULE_SPEC.md)
