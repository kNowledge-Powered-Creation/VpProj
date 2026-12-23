#!/usr/bin/env bash
# 双平台构建入口：同一条命令产出 Windows 与 Linux 的可安装/可执行产物（在 Windows、Linux 构建机上都能产出全部四个目标）。
#
# 用法：
#   ./build_platforms.sh                       # 全量：win-x64 / win-arm64 / linux-x64 / linux-arm64
#   ./build_platforms.sh win-x64 linux-x64     # 只构建指定目标
#
# 产出（build-out/ 下）：
#   win-<arch>/app/                                          Windows 发布目录（VpProj.App.exe + 四类模块程序集 + 自带 .NET 运行时）
#   win-<arch>/dist/VP-Proj-<版本>-windows-<arch>-setup.zip    Windows 安装包（解压即安装，不需要预装 .NET）
#   linux-<arch>/app/                                        Linux 发布目录（VpProj.App + 四类模块程序集 + 自带 .NET 运行时）
#   linux-<arch>/dist/VP-Proj-<版本>-linux-<arch>.tar.gz      Linux 分发包（解压即用，含启动脚本与 install.sh）
#   <目标>/platform-artifact.json                            产物集成声明（模块包含状态与版本）
#   <目标>/build-report.txt                                  该目标的构建日志
#   <目标>/verify/ARTIFACT_CHECK.txt                          该产物的核对记录
#
# 规则：
#   * 每个目标都从一份不含任何中间产物的源码快照构建，因此可重复执行、目标之间互不串扰；
#   * 只用 .NET 8 SDK，不引入第三方 UI 框架；启动程序由 SDK 按目标平台生成（Windows=PE，Linux=ELF）；
#   * 产物是否合格由核对用例判定（模块齐全、隔离成立、两端一致），构建脚本不自我宣告通过。
set -u

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
SDK_DIR="${DOTNET_ROOT:-$ROOT/dotnet}"
[ -d "$SDK_DIR" ] || SDK_DIR="$ROOT/../dotnet"
export DOTNET_ROOT="$SDK_DIR"
export PATH="$SDK_DIR:$PATH"
export DOTNET_CLI_TELEMETRY_OPTOUT=1
export DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1
export DOTNET_NOLOGO=1

OUT="${OUT:-$ROOT/build-out}"
TOOL_DIR="$OUT/_tool"
TOOL="$TOOL_DIR/ArtifactTool.dll"
TOOL_LOG="$OUT/tool-build.log"
CONFIG="${CONFIG:-Release}"
VERSION="1.0.0"
ALL=(win-x64 win-arm64 linux-x64 linux-arm64)
TARGETS=("$@")
[ ${#TARGETS[@]} -eq 0 ] && TARGETS=("${ALL[@]}")

command -v dotnet >/dev/null 2>&1 || { echo "未找到 dotnet：请设置 DOTNET_ROOT"; exit 2; }

# 打包脚本用 Python：Windows 上 `python3` 往往是应用商店的占位程序（直接以 9009 退出、不执行脚本），
# 必须实跑一次才能判定可用；`python` 则相反。两端按同一顺序挑出真正能跑的解释器。
PYTHON=""
for candidate in python3 python; do
  if command -v "$candidate" >/dev/null 2>&1 && "$candidate" -c "import zipfile, tarfile" >/dev/null 2>&1; then
    PYTHON="$candidate"
    break
  fi
done
[ -n "$PYTHON" ] || { echo "未找到可用的 Python 3（需要 zipfile / tarfile 模块）：请安装 Python 3 后重试"; exit 2; }

# 构建隔离：每个目标都从一份“全新源码快照”构建，快照里不含任何 bin/obj。
# 同一源目录被反复以不同运行目标构建时，SDK 会沿用上一目标在工程 obj/ 里留下的程序集特性文件与解析缓存，
# 造成重复定义之类的串扰；从快照构建可以从根上避免。
stage_source() {
  local label="$1" dest="$2"
  rm -rf "$dest"
  mkdir -p "$dest/src" "$dest/tools"
  # 排除任意层级的 bin/obj 与构建输出目录：工程目录里的 bin/obj 含指向产物目录的符号链接，
  # 带进快照后一旦旧产物被删，快照里的源码就变成断链，反而污染“干净快照”。
  ( cd "$ROOT" && tar --exclude=bin --exclude=obj --exclude=build-out --exclude='*/fonts/_*' -cf - src tools/ArtifactTool tools/*.py ) |
    ( cd "$dest" && tar -xf - )
  echo "  $label 源码快照：$dest/src"
}

# 产物声明工具：从该目标的源码快照编译一次（它引用同一批模块，必须与本次目标同源）。
# 工具只在本机运行时里读产物文件，输出到统一目录供后续所有目标与核对阶段使用。
build_tool() {
  local snapshot="$1"
  rm -rf "$TOOL_DIR"
  mkdir -p "$TOOL_DIR"
  # 工具工程的同级目录会被默认编译项当作源码；这里用独立的 obj/ 目录承载中间产物，并在成功后再刷新输出目录。
  # 每次都先清空并整体重建输出目录，避免上一目标留下的文件与新产物混杂。
  dotnet build "$snapshot/tools/ArtifactTool/ArtifactTool.csproj" -c "$CONFIG" \
    -o "$TOOL_DIR" > "$TOOL_LOG" 2>&1 \
    || { echo "产物声明工具编译失败，详见 $TOOL_LOG："; grep -E "error|警告" "$TOOL_LOG" | head -5; return 1; }
  [ -f "$TOOL" ] || { echo "产物声明工具编译后未生成 $TOOL，详见 $TOOL_LOG"; return 1; }
}

# 核对阶段的工具：与目标无关，从一次独立快照编译，避免复用上一目标留下的中间目录。
build_tool_final() {
  local snapshot="$OUT/_tool-src"
  stage_source "tool" "$snapshot"
  build_tool "$snapshot"
}

echo "SDK 版本：$(dotnet --version)"
echo "输出目录：$OUT"
FAILED=0

# 声明工具先建一份（与目标平台无关，只读产物文件）。
mkdir -p "$OUT"
build_tool_final || exit 2


for rid in "${TARGETS[@]}"; do
  case "$rid" in
    win-x64|win-arm64|linux-x64|linux-arm64) ;;
    *) echo "未知目标：$rid"; FAILED=1; continue ;;
  esac

  work="$OUT/$rid"
  stage="$work/src-snapshot"
  log="$work/build-report.txt"
  rm -rf "$work"
  mkdir -p "$work/app" "$work/dist"

  echo "================ $rid ================"
  {
    echo "目标：$rid"
    echo "版本：$VERSION"
    echo "SDK：$(dotnet --version)"
    echo
  } > "$log"

  stage_source "$rid" "$stage"
  # 发布：按运行目标生成启动程序与四类模块程序集。
  #   Windows 与 Linux 都自带 .NET 运行时：解压即可运行，不要求目标机预装 .NET，也不需要联网。
  # 只靠运行目标与输出目录分隔各目标，不另指中间目录——快照本身是干净的，一次构建内各工程仍用各自的
  # 默认中间目录，不会出现同名程序集特性文件被收两遍的问题。
  self_contained=true
  if ! dotnet publish "$stage/src/VpProj.App/VpProj.App.csproj" -c "$CONFIG" \
        -r "$rid" --self-contained "$self_contained" -p:UseAppHost=true \
        -o "$work/app" >> "$log" 2>&1; then
    echo "[失败] $rid 发布失败，详见 $log"
    FAILED=1
    continue
  fi

  # 去掉调试符号：交付目录只保留运行所需文件。
  rm -f "$work/app/"*.pdb

  # 产物集成声明：由产物本身（程序集是否存在、版本是否可读）决定，不由构建脚本填写。
  # 声明生成在构建机的运行时里执行——产物目录里可能是另一平台的程序集，不能加载，只做文件读取。
  if ! dotnet "$TOOL" describe "$work/app" "$rid" >> "$log" 2>&1; then
    echo "[失败] $rid 产物集成声明生成失败（模块不全或版本不可读），详见 $log"
    FAILED=1
    continue
  fi
  cp "$work/app/platform-artifact.json" "$work/platform-artifact.json"

  if [ "${rid#win-}" != "$rid" ]; then
    arch="${rid#win-}"
    if ! "$PYTHON" "$ROOT/tools/make_windows_package.py" "$work/app" "$work/dist" "$VERSION" "$rid" >> "$log" 2>&1; then
      echo "[失败] $rid 安装包制作失败，详见 $log"
      FAILED=1
      continue
    fi
    echo "[完成] Windows 发布目录：$work/app"
    echo "[完成] Windows 安装包：$(ls "$work/dist")"
  else
    arch="${rid#linux-}"
    if ! "$PYTHON" "$ROOT/tools/make_linux_package.py" "$work/app" "$work/dist" "$VERSION" "$rid" >> "$log" 2>&1; then
      echo "[失败] $rid 分发包制作失败，详见 $log"
      FAILED=1
      continue
    fi
    echo "[完成] Linux 发布目录：$work/app"
    echo "[完成] Linux 分发包：$(ls "$work/dist")"
  fi

  {
    echo
    echo "产物清单："
    ( cd "$work/app" && find . -type f | sed 's|^\./|  |' | sort )
  } >> "$log"
done

echo
echo "================ 构建汇总 ================"
for rid in "${TARGETS[@]}"; do
  d="$OUT/$rid"
  if [ -f "$d/platform-artifact.json" ] && ls "$d/dist" >/dev/null 2>&1; then
    echo "  $rid：已产出（$(ls "$d/dist" | head -1)）"
  else
    echo "  $rid：未产出"
    FAILED=1
  fi
done

# 全部目标产出后逐份核对：产物集成声明、四类模块隔离、两套系统宿主一致性、两端产物互认。
# 核对在构建机的本机运行时里执行，只读产物文件、不加载其中的程序集；同一套用例对两端产物得到同一结论。
echo
echo "================ 产物核对 ================"
build_tool_final || exit 2
for rid in "${TARGETS[@]}"; do
  app="$OUT/$rid/app"
  if [ ! -d "$app" ]; then
    echo "  $rid：跳过（未产出）"
    continue
  fi
  mkdir -p "$OUT/$rid/verify"
  if VP_BUILD_OUT="$OUT" dotnet "$TOOL" check "$app" "$rid" "$OUT/$rid/verify" > "$OUT/$rid/verify-run.log" 2>&1; then
    echo "  $rid：核对通过（$(grep -c '  PASS' "$OUT/$rid/verify/ARTIFACT_CHECK.txt") 项）"
  else
    echo "  $rid：核对未通过，详见 $OUT/$rid/verify/ARTIFACT_CHECK.txt"
    FAILED=1
  fi
done

exit $FAILED