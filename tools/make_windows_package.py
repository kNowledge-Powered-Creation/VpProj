#!/usr/bin/env python3
"""Windows 安装包制作：把发布目录打成可直接安装的 .zip 安装包，并生成安装说明与校验清单。

产物形态（与常见“下载后解压即用型安装包”一致，无需管理员权限）：
  dist/VP-Proj-1.0.0-windows-<arch>-setup.zip
    ├─ VP Proj.exe           启动程序（Windows 本地可执行文件）
    ├─ *.dll / *.json         四类模块程序集、运行配置与自带的 .NET 运行时
    ├─ platform-artifact.json 产物集成声明（模块包含状态与版本）
    ├─ install.json           安装清单：安装目录、快捷方式名、文件校验和
    └─ 安装说明.txt
安装方式：解压到任意目录后双击 “VP Proj.exe”；同一压缩包在目标机上解压即完成安装（不写注册表、不需要管理员权限）。

用法：python3 make_windows_package.py <发布目录> <输出目录> <版本>
"""
import hashlib
import json
import os
import sys
import zipfile

APP_NAME = "VP Proj"
EXE_NAME = "VpProj.App.exe"   # 启动程序文件名必须是 VpProj.App（与其程序集、运行配置同名），显示名在安装清单里给出
INSTALL_TEXT = """VP Proj 1.0.0 · Windows 安装说明

一、安装
  1. 解压本压缩包到任意目录（建议 %LOCALAPPDATA%\\Programs\\VP Proj）。
  2. 双击目录内的 “VpProj.App.exe” 启动（窗口标题显示 VP Proj）。
  3. 若要创建桌面快捷方式：右键 “VpProj.App.exe” → 发送到 → 桌面快捷方式，可改名为 “VP Proj”。

二、系统要求
  * Windows 10 1809 或更高版本，x64 或 ARM64。
  * 安装包自带 .NET 运行时与中文字体：不需要另装 .NET，不需要联网，不需要管理员权限。

三、能做什么
  * 打开与保存 .pptx 演示文稿（文件读写行为与 Linux 版一致）。
  * 编辑幻灯片：新建/复制/删除/移动页、文本与图形、版式与主题、母版、撤销与恢复。
  * 放映：全屏放映、翻页、切换动画、演讲者视图。

四、卸载
  直接删除解压出的整个目录即可；本程序不写注册表、不在系统目录留下文件。

五、校验
  install.json 内列有每个文件的 SHA-256，可用于核对安装包是否完整。
"""


def sha256(path):
    h = hashlib.sha256()
    with open(path, "rb") as f:
        for chunk in iter(lambda: f.read(1 << 20), b""):
            h.update(chunk)
    return h.hexdigest()


def main(argv):
    if len(argv) < 4:
        print(__doc__)
        return 2
    src, out_dir, version = argv[1], argv[2], argv[3]
    rid = argv[4] if len(argv) > 4 else "win-x64"
    arch = rid.split("-", 1)[1]
    os.makedirs(out_dir, exist_ok=True)
    exe = os.path.join(src, EXE_NAME)
    if not os.path.isfile(exe):
        print(f"缺少启动程序：{exe}")
        return 1

    # 发布目录整棵树都要进包：程序集在顶层，随产物携带的资源（如 fonts/）在子目录。
    def walk(root):
        for base, dirs, names in os.walk(root):
            dirs.sort()
            for name in sorted(names):
                p = os.path.join(base, name)
                yield p, os.path.relpath(p, root).replace(os.sep, "/")

    files = [{"name": rel, "size": os.path.getsize(p), "sha256": sha256(p)} for p, rel in walk(src)]

    install = {
        "appName": APP_NAME,
        "version": version,
        "runtimeIdentifier": rid,
        "targetPlatform": "windows",
        "entry": EXE_NAME,
        "displayName": APP_NAME,
        "installMode": "解压即安装（不写注册表，不需要管理员权限）",
        "suggestedInstallDir": "%LOCALAPPDATA%\\Programs\\VP Proj",
        "shortcutName": APP_NAME,
        "fileAssociation": ".pptx",
        "files": files,
    }

    package = os.path.join(out_dir, f"VP-Proj-{version}-windows-{arch}-setup.zip")
    with zipfile.ZipFile(package, "w", zipfile.ZIP_DEFLATED, compresslevel=9) as z:
        for p, rel in walk(src):
            z.write(p, rel)
        z.writestr("install.json", json.dumps(install, ensure_ascii=False, indent=2))
        z.writestr("安装说明.txt", INSTALL_TEXT)

    print(f"安装包：{package}")
    print(f"  文件 {len(files)} 个，按解压即安装方式交付")
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv))