#!/usr/bin/env python3
"""产物文件级核对：把每个平台的发布目录当成“要交出去的东西”逐件检查。

判定口径（与构建脚本写出的 platform-artifact.json 互相独立，防止脚本自己说自己通过）：
  * 启动程序：必须是该平台的本地可执行文件（Windows=PE/MZ、Linux=ELF，架构与运行目标一致），
    同时必须有同名 .dll 与 .runtimeconfig.json。
  * 程序集：VpProj.*.dll 必须是合法的 .NET 程序集（PE 头 + CLI 头部），四类模块齐全。
  * 平台专属文件：Linux 产物不得含 Windows 专属件（.exe/.bat/.cmd/.ps1）与 Mach-O，Windows 产物不得含 Mach-O/ELF。
  * 清单：*.deps.json / *.runtimeconfig.json 里的运行目标必须与声明一致。

用法：python3 check_artifacts.py <构建根目录> [--json <输出路径>] [--manifest-per-dir]
"""
import json
import os
import struct
import sys

MODULES = {"edit": "VpProj.Edit.dll", "play": "VpProj.Play.dll", "fileio": "VpProj.Opc.dll", "ui": "VpProj.Ui.dll"}
APP = "VpProj.App"


def kind_of(path):
    with open(path, "rb") as f:
        head = f.read(4096)
    if head[:4] == b"\x7fELF":
        return "elf"
    if len(head) >= 4 and struct.unpack("<I", head[:4])[0] in (0xFEEDFACF, 0xFEEDFACE, 0xCFFAEDFE, 0xCEFAEDFE, 0xCAFEBABE):
        return "macho"
    if head[:2] == b"MZ":
        return "pe"
    return "other"


def elf_machine(path):
    """ELF 头里的目标机器码：0x3E 为 x86-64，0xB7 为 AArch64。"""
    with open(path, "rb") as f:
        head = f.read(20)
    return struct.unpack("<H", head[18:20])[0]


def pe_machine(path):
    with open(path, "rb") as f:
        data = f.read(0x400)
    pe = struct.unpack("<I", data[0x3C:0x40])[0]
    if data[pe:pe + 4] != b"PE\x00\x00":
        return None
    return struct.unpack("<H", data[pe + 4:pe + 6])[0]


def is_dotnet_assembly(path):
    """PE 头 + 第 15 号数据目录（CLI 头）非零即 .NET 程序集。"""
    with open(path, "rb") as f:
        data = f.read(4096)
    if data[:2] != b"MZ":
        return False
    pe = struct.unpack("<I", data[0x3C:0x40])[0]
    if data[pe:pe + 4] != b"PE\x00\x00":
        return False
    opt = pe + 24
    magic = struct.unpack("<H", data[opt:opt + 2])[0]
    data_dir = opt + (96 if magic == 0x10B else 112)
    rva, size = struct.unpack("<II", data[data_dir + 14 * 8:data_dir + 14 * 8 + 8])
    return rva != 0 and size != 0


def arch_of_rid(rid):
    return rid.split("-", 1)[1] if "-" in rid else ""


def check_dir(root, rid):
    """检查一份发布目录；返回 (通过项, [问题])。"""
    ok = []
    problems = []

    def expect(cond, good, bad):
        if cond:
            ok.append(good)
        else:
            problems.append(bad)

    if not os.path.isdir(root):
        return ok, [f"{root} 不存在"]
    win = rid.startswith("win-")
    exe_name = (APP + ".exe") if win else APP
    exe = os.path.join(root, exe_name)
    expect(os.path.isfile(exe), f"{rid} 启动程序存在：{exe_name}", f"{rid} 缺少启动程序 {exe_name}")

    if os.path.isfile(exe):
        k = kind_of(exe)
        expect(k == ("pe" if win else "elf"), f"{rid} 启动程序格式正确：{k}", f"{rid} 启动程序格式为 {k}，不符合该平台要求")
        if win:
            machine = pe_machine(exe)
            expect(machine == (0x8664 if "x64" in rid else 0xAA64), f"{rid} 启动程序架构正确",
                   f"{rid} 启动程序架构码 {machine} 与运行目标不符")
        else:
            want = 0xB7 if "arm64" in rid else 0x3E
            cpu = elf_machine(exe) if k == "elf" else -1
            expect(cpu == want, f"{rid} 启动程序架构正确（机器码 {hex(cpu)}）",
                   f"{rid} 启动程序架构码 {hex(cpu)} 与运行目标不符")
    # Linux 分发包里的可执行位由打包脚本按文件名写进 tar（见 make_linux_package.py），与发布目录在构建机上的权限位无关，这里不核对。
    expect(os.path.isfile(os.path.join(root, APP + ".dll")), f"{rid} 启动程序集存在", f"{rid} 缺少 {APP}.dll")
    expect(os.path.isfile(os.path.join(root, APP + ".runtimeconfig.json")), f"{rid} 运行配置存在", f"{rid} 缺少运行配置")

    for mid, dll in MODULES.items():
        p = os.path.join(root, dll)
        expect(os.path.isfile(p), f"{rid} 含模块程序集 {dll}", f"{rid} 缺少模块程序集 {dll}")
        if os.path.isfile(p):
            expect(is_dotnet_assembly(p), f"{rid} {dll} 为合法 .NET 程序集", f"{rid} {dll} 不是合法的 .NET 程序集")

    if os.path.isfile(os.path.join(root, APP + ".deps.json")):
        deps = json.load(open(os.path.join(root, APP + ".deps.json"), encoding="utf-8"))
        target = next(iter(deps.get("targets", {})), "")
        # 框架依赖发布时，目标节点的键是框架名（.NETCoreApp,Version=v8.0），运行目标写在 runtimeTarget 里。
        expect(bool(target), f"{rid} 依赖清单目标节点存在", f"{rid} 依赖清单缺少目标节点")
        runtime = deps.get("runtimeTarget", {}).get("name", "")
        # 框架依赖发布时清单写作 “.NETCoreApp,Version=v8.0/<运行目标>”，前缀随 SDK 版本，判定只看运行目标后缀。
        expect(runtime.endswith("/" + rid), f"{rid} 运行目标声明正确", f"{rid} 运行目标声明为 {runtime}")

    others = []
    for name in sorted(os.listdir(root)):
        p = os.path.join(root, name)
        if not os.path.isfile(p) or name in ("platform-artifact.json",):
            continue
        k = kind_of(p)
        if win and k in ("macho", "elf"):
            others.append(name + ":" + k)
        if not win and k == "macho":
            others.append(name + ":" + k)
        if not win and name.lower().endswith((".exe", ".bat", ".cmd", ".ps1")):
            others.append(name + ":windows-only")
    expect(not others, f"{rid} 无非本平台文件", f"{rid} 含非本平台文件：{','.join(others)}")

    return ok, problems


def main(argv):
    if len(argv) < 2:
        print(__doc__)
        return 2
    root = os.path.abspath(argv[1])
    out = None
    if "--json" in argv:
        out = argv[argv.index("--json") + 1]
    per_dir = "--manifest-per-dir" in argv

    # 构建根目录布局：<root>/<rid>/app|publish/...
    dirs = []
    manifest = []
    for rid in sorted(os.listdir(root)):
        base = os.path.join(root, rid)
        if not os.path.isdir(base):
            continue
        for sub in ("app", "publish"):
            d = os.path.join(base, sub)
            if os.path.isfile(os.path.join(d, "platform-artifact.json")) or (
                    os.path.isfile(os.path.join(d, APP + ".deps.json")) and not dirs):
                dirs.append((rid, d))
                break
        mf = os.path.join(base, "platform-artifact.json")
        if os.path.isfile(mf):
            manifest.append(mf)

    if not dirs:
        print("没有找到发布目录")
        return 1

    all_ok, all_bad = [], []
    for rid, d in dirs:
        ok, bad = check_dir(d, rid)
        all_ok += ok
        all_bad += bad
        print(f"== {rid}  {d}")
        for line in ok:
            print("  PASS " + line)
        for line in bad:
            print("  FAIL " + line)

    # 跨产物：四类模块齐全、版本一致、平台标签各自正确
    if len(manifest) >= 2:
        arts = [json.load(open(m, encoding="utf-8")) for m in manifest]
        versions = {a.get("version") for a in arts}
        if len(versions) == 1:
            all_ok.append(f"两端产物版本一致：{versions.pop()}")
        else:
            all_bad.append(f"两端产物版本不一致：{sorted(versions)}")
        for a in arts:
            miss = [m for m in MODULES if not a.get("modules", {}).get(m)]
            if miss:
                all_bad.append(f"{a.get('runtimeIdentifier')} 声明缺模块 {miss}")
            else:
                all_ok.append(f"{a.get('runtimeIdentifier')} 声明四模块齐全")
            if a.get("targetPlatform") not in ("windows", "linux"):
                all_bad.append(f"{a.get('runtimeIdentifier')} 平台标签异常：{a.get('targetPlatform')}")
    else:
        all_bad.append(f"产物声明不足两份：{len(manifest)}")

    print()
    print(f"核对：{len(all_ok)} 项通过，{len(all_bad)} 项不通过")
    result = {"ok": not all_bad, "passed": len(all_ok), "failed": len(all_bad),
              "problems": all_bad, "checks": all_ok, "dirs": [d for _, d in dirs],
              "manifests": manifest}
    if out:
        with open(out, "w", encoding="utf-8") as f:
            json.dump(result, f, ensure_ascii=False, indent=2)
    return 0 if not all_bad else 1


if __name__ == "__main__":
    sys.exit(main(sys.argv))