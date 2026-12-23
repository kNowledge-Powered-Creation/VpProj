#!/usr/bin/env python3
"""Linux 分发包制作：把发布目录打成解压即用的 .tar.gz，并带上启动脚本、安装 / 卸载脚本、桌面菜单项与校验清单。

产物形态：
  dist/VP-Proj-<版本>-linux-<arch>.tar.gz
    └─ VP-Proj-<版本>-linux-<arch>/
        ├─ vp-proj                启动脚本（可直接双击或在终端运行；可带一个 .pptx 路径）
        ├─ VpProj.App             启动程序（ELF，本包自带 .NET 运行时，目标机不需要另装 .NET）
        ├─ *.dll / *.so / *.json  四类模块程序集、运行时与运行配置
        ├─ fonts/                 随包字体
        ├─ install.sh             装到 ~/.local/share/vp-proj，并登记应用菜单项与 .pptx 打开方式（不需要 root）
        ├─ uninstall.sh           卸载
        ├─ vp-proj.svg            应用图标
        ├─ platform-artifact.json 产物集成声明
        ├─ install.json           安装清单与每个文件的 SHA-256
        └─ 安装说明.txt

包在任何构建机上都能制作（含 Windows）：可执行位在打包时按文件名写进 tar，不依赖构建机文件系统的权限位。

用法：python3 make_linux_package.py <发布目录> <输出目录> <版本> <运行目标>
"""
import hashlib
import io
import json
import os
import sys
import tarfile
import time

APP_NAME = "VP Proj"
EXE_NAME = "VpProj.App"
EXECUTABLES = {"VpProj.App", "createdump", "vp-proj", "install.sh", "uninstall.sh"}

LAUNCHER = """#!/bin/sh
# VP Proj 启动脚本：从本脚本所在目录启动（经符号链接调用也能找到真实位置）。
SELF="$0"
if command -v readlink >/dev/null 2>&1; then
  REAL="$(readlink -f "$0" 2>/dev/null)" && [ -n "$REAL" ] && SELF="$REAL"
fi
HERE="$(cd "$(dirname "$SELF")" && pwd)"
exec "$HERE/VpProj.App" "$@"
"""

INSTALL_SH = """#!/bin/sh
# 把 VP Proj 装到当前用户目录（不需要 root）：程序文件、应用菜单项、.pptx 打开方式、命令行入口 vp-proj。
set -e
HERE="$(cd "$(dirname "$0")" && pwd)"
DATA="${XDG_DATA_HOME:-$HOME/.local/share}"
DEST="$DATA/vp-proj"
BIN="$HOME/.local/bin"
if [ "$HERE" != "$DEST" ]; then
  rm -rf "$DEST"
  mkdir -p "$DEST"
  cp -R "$HERE/." "$DEST/"
fi
chmod +x "$DEST/VpProj.App" "$DEST/vp-proj" "$DEST/install.sh" "$DEST/uninstall.sh" 2>/dev/null || true
[ -f "$DEST/createdump" ] && chmod +x "$DEST/createdump" || true
mkdir -p "$BIN" "$DATA/applications" "$DATA/icons/hicolor/scalable/apps"
ln -sf "$DEST/vp-proj" "$BIN/vp-proj"
cp "$DEST/vp-proj.svg" "$DATA/icons/hicolor/scalable/apps/vp-proj.svg"
cat > "$DATA/applications/vp-proj.desktop" <<EOF
[Desktop Entry]
Type=Application
Name=VP Proj
Name[zh_CN]=VP Proj 演示文稿
Comment=Edit and present PowerPoint (.pptx) slides
Comment[zh_CN]=编辑与放映 PowerPoint（.pptx）演示文稿
Exec="$DEST/vp-proj" %f
Icon=vp-proj
Terminal=false
Categories=Office;Presentation;
MimeType=application/vnd.openxmlformats-officedocument.presentationml.presentation;
StartupWMClass=vp-proj
EOF
command -v update-desktop-database >/dev/null 2>&1 && update-desktop-database "$DATA/applications" >/dev/null 2>&1 || true
echo "VP Proj 已安装到 $DEST"
echo "  启动：在应用菜单里找 “VP Proj”，或在终端运行 $BIN/vp-proj [文稿.pptx]"
case ":$PATH:" in
  *":$BIN:"*) ;;
  *) echo "  提示：$BIN 不在 PATH 中，可直接运行 $DEST/vp-proj" ;;
esac
"""

UNINSTALL_SH = """#!/bin/sh
# 卸载 VP Proj：删除 install.sh 放下的全部文件（用户自己的文稿不受影响）。
DATA="${XDG_DATA_HOME:-$HOME/.local/share}"
rm -f "$HOME/.local/bin/vp-proj" "$DATA/applications/vp-proj.desktop" "$DATA/icons/hicolor/scalable/apps/vp-proj.svg"
rm -rf "$DATA/vp-proj"
command -v update-desktop-database >/dev/null 2>&1 && update-desktop-database "$DATA/applications" >/dev/null 2>&1 || true
echo "VP Proj 已卸载"
"""

ICON_SVG = """<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 64 64">
  <rect x="4" y="4" width="56" height="56" rx="13" fill="#9F67D2"/>
  <rect x="14" y="17" width="36" height="24" rx="3" fill="#FFFFFF"/>
  <path d="M27 23v12l10-6z" fill="#8752B7"/>
  <path d="M32 41v7M24 49h16" stroke="#FFFFFF" stroke-width="3" stroke-linecap="round"/>
</svg>
"""

INSTALL_TEXT = """VP Proj {version} · Linux（{arch}）安装说明

一、直接运行（不安装）
  1. 解压：tar -xzf VP-Proj-{version}-linux-{arch}.tar.gz
  2. 进入解压出的目录，运行 ./vp-proj（或在文件管理器里双击 vp-proj）。
     打开已有文稿：./vp-proj 路径/文稿.pptx

二、安装到当前用户（可选，不需要 root）
  在解压出的目录里运行 ./install.sh：
    * 程序装到 ~/.local/share/vp-proj；
    * 应用菜单里出现 “VP Proj”，.pptx 文件的“打开方式”里可以选它；
    * 终端命令 vp-proj（~/.local/bin/vp-proj）。
  卸载：运行 ~/.local/share/vp-proj/uninstall.sh。

三、系统要求
  * x86-64 或 ARM64 的 Linux 桌面，glibc 2.23 或更高（Ubuntu 16.04+、Debian 9+、Fedora、openSUSE、统信 UOS、银河麒麟等）。
  * 图形会话：X11，或 Wayland 下的 XWayland（主流桌面默认都带）。需要系统库 libX11（桌面系统自带）。
  * 本包自带 .NET 运行时与中文字体，不需要另外安装 .NET，也不需要联网。
  * 可选增强（没有也能用）：
      - zenity 或 kdialog：有则“打开 / 保存”用系统文件对话框，没有则用内置文件对话框；
      - gdk-pixbuf（GNOME / KDE / Xfce 桌面自带）：用于显示 JPEG / GIF / BMP 图片，PNG 不需要；
      - libXcursor：用桌面主题的鼠标指针，没有则用 X11 自带指针。

四、常见问题
  * 提示“无法打开窗口：没有图形会话”：请在桌面环境的终端里启动；通过 SSH 登录时需要设置 DISPLAY。
  * 高分屏上界面偏小或偏大：程序按桌面的缩放设置（Xft.dpi）自动缩放；也可以手动指定，例如 VP_SCALE=1.5 ./vp-proj。
  * 想固定使用内置文件对话框：VP_FILE_DIALOG=builtin ./vp-proj。

五、校验
  install.json 内列有每个文件的 SHA-256，可用于核对安装包是否完整。
"""


def sha256_bytes(data):
    return hashlib.sha256(data).hexdigest()


def main(argv):
    if len(argv) < 5:
        print(__doc__)
        return 2
    src, out_dir, version, rid = argv[1], argv[2], argv[3], argv[4]
    arch = rid.split("-", 1)[1]
    os.makedirs(out_dir, exist_ok=True)
    exe = os.path.join(src, EXE_NAME)
    if not os.path.isfile(exe):
        print(f"缺少启动程序：{exe}")
        return 1
    with open(exe, "rb") as f:
        if f.read(4) != b"\x7fELF":
            print(f"启动程序不是 ELF 可执行文件：{exe}")
            return 1

    def walk(root):
        for base, dirs, names in os.walk(root):
            dirs.sort()
            for name in sorted(names):
                p = os.path.join(base, name)
                yield p, os.path.relpath(p, root).replace(os.sep, "/")

    entries = []   # (包内相对路径, 字节内容)
    for p, rel in walk(src):
        with open(p, "rb") as f:
            entries.append((rel, f.read()))
    extras = {
        "vp-proj": LAUNCHER,
        "install.sh": INSTALL_SH,
        "uninstall.sh": UNINSTALL_SH,
        "vp-proj.svg": ICON_SVG,
        "安装说明.txt": INSTALL_TEXT.format(version=version, arch=arch),
    }
    for name, text in extras.items():
        entries.append((name, text.encode("utf-8")))

    install = {
        "appName": APP_NAME,
        "version": version,
        "runtimeIdentifier": rid,
        "targetPlatform": "linux",
        "entry": "vp-proj",
        "executable": EXE_NAME,
        "displayName": APP_NAME,
        "selfContained": True,
        "installMode": "解压即用；可选 install.sh 装到当前用户目录（不需要 root）",
        "suggestedInstallDir": "~/.local/share/vp-proj",
        "fileAssociation": ".pptx",
        "files": [{"name": rel, "size": len(data), "sha256": sha256_bytes(data)} for rel, data in entries],
    }
    entries.append(("install.json", json.dumps(install, ensure_ascii=False, indent=2).encode("utf-8")))

    top = f"VP-Proj-{version}-linux-{arch}"
    package = os.path.join(out_dir, top + ".tar.gz")
    stamp = int(time.time())
    with tarfile.open(package, "w:gz", compresslevel=9, format=tarfile.PAX_FORMAT) as tar:
        folders = set()

        def add_dir(path):
            if path in folders:
                return
            parent = path.rsplit("/", 1)[0] if "/" in path else None
            if parent:
                add_dir(parent)
            info = tarfile.TarInfo(path)
            info.type = tarfile.DIRTYPE
            info.mode = 0o755
            info.mtime = stamp
            tar.addfile(info)
            folders.add(path)

        add_dir(top)
        for rel, data in sorted(entries):
            if "/" in rel:
                add_dir(top + "/" + rel.rsplit("/", 1)[0])
            info = tarfile.TarInfo(top + "/" + rel)
            info.size = len(data)
            info.mtime = stamp
            base = rel.rsplit("/", 1)[-1]
            # 可执行位按文件名写入：启动程序、脚本与运行时自带的辅助程序可执行，其余只读写。
            info.mode = 0o755 if base in EXECUTABLES or base.endswith(".so") else 0o644
            tar.addfile(info, io.BytesIO(data))

    print(f"分发包：{package}")
    print(f"  文件 {len(entries)} 个，自带运行时，解压即用")
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv))
