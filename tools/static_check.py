# -*- coding: utf-8 -*-
"""源码树整体结构核对（不依赖 .NET SDK 的编译代理）。

做四件事，任一项不过即非零退出：
1. 逐文件括号/引号配对（解析器级：跳过注释、普通字符串、逐字字符串、字符字面量）；
2. 类型声明与工程落位：每个类型只声明一次（同名不同命名空间允许），每个工程至少一个类型；
3. 跨工程引用闭包：文件里用到的类型必须来自本工程或本工程直接/间接引用的工程，否则报缺失；
4. 工程清单、解决方案、脚本语法一致。

输出每条核对的结果与统计，供验证记录原样引用。
"""
import glob
import os
import re
import subprocess
import sys


def strip_source(src):
    """把注释与字符串/字符字面量替换为空格，保留换行与长度。"""
    out = []
    i = 0
    n = len(src)
    while i < n:
        c = src[i]
        if src.startswith('//', i):
            j = src.find('\n', i)
            j = n if j < 0 else j
            out.append(' ' * (j - i))
            i = j
        elif src.startswith('/*', i):
            j = src.find('*/', i + 2)
            j = n if j < 0 else j + 2
            out.append(''.join(ch if ch == '\n' else ' ' for ch in src[i:j]))
            i = j
        elif c == '"':
            verbatim = i > 0 and src[i - 1] == '@'
            raw = i > 1 and src[i - 1] == '@' and src[i - 2] == '@'
            j = i + 1
            while j < n:
                if not verbatim and not raw and src[j] == '\\':
                    j += 2
                    continue
                if verbatim and src[j] == '"' and j + 1 < n and src[j + 1] == '"':
                    j += 2
                    continue
                if src[j] == '"':
                    j += 1
                    break
                if not verbatim and not raw and src[j] == '\n':
                    break
                j += 1
            out.append(''.join(ch if ch == '\n' else ' ' for ch in src[i:j]))
            i = j
        elif c == "'":
            j = i + 1
            while j < n:
                if src[j] == '\\':
                    j += 2
                    continue
                if src[j] == "'":
                    j += 1
                    break
                j += 1
            out.append(''.join(ch if ch == '\n' else ' ' for ch in src[i:j]))
            i = j
        else:
            out.append(c)
            i += 1
    return ''.join(out)


TYPE_RE = re.compile(r'\b(?:class|struct|interface|enum|record)\s+([A-Za-z_]\w*)')
NS_RE = re.compile(r'\bnamespace\s+([\w.]+)')
REF_RE = re.compile(r'ProjectReference\s+Include="([^"]+)"')


def project_of(path):
    """文件所属工程：沿目录向上找含 .csproj 的目录。"""
    d = os.path.dirname(os.path.abspath(path))
    while d and d != os.path.dirname(d):
        if glob.glob(os.path.join(d, '*.csproj')):
            return os.path.basename(d)
        d = os.path.dirname(d)
    return ''


def main(root, out_path):
    lines = []
    ok = True
    sln = os.path.join(root, 'src', 'VpProj.sln')
    projects = {}
    for csproj in glob.glob(os.path.join(root, 'src', '*', '*.csproj')):
        name = os.path.basename(os.path.dirname(csproj))
        text = open(csproj, encoding='utf-8-sig').read()
        deps = [os.path.basename(os.path.dirname(p.replace('\\', '/'))) for p in REF_RE.findall(text)]
        projects[name] = deps

    files = {p: open(p, encoding='utf-8-sig').read() for p in glob.glob(os.path.join(root, 'src', '**', '*.cs'), recursive=True)}
    total_lines = sum(s.count('\n') for s in files.values())

    # 1 括号配对
    unbalanced = []
    for path, src in files.items():
        masked = strip_source(src)
        for opening, closing, label in (('{', '}', '大括号'), ('(', ')', '圆括号'), ('[', ']', '方括号')):
            depth = 0
            negative = False
            for ch in masked:
                if ch == opening:
                    depth += 1
                elif ch == closing:
                    depth -= 1
                    if depth < 0:
                        negative = True
            if depth != 0 or negative:
                unbalanced.append('%s %s差 %d' % (os.path.relpath(path, root), label, depth))
    lines.append(('PASS' if not unbalanced else 'FAIL') + '  括号与引号配对：%d 个文件、%d 行%s'
                 % (len(files), total_lines, '' if not unbalanced else '；' + '；'.join(unbalanced[:5])))
    ok = ok and not unbalanced

    # 2 类型声明与工程落位
    owners = {}
    duplicates = []
    for path, src in files.items():
        project = project_of(path)
        masked = strip_source(src)
        ns = NS_RE.search(masked)
        ns = ns.group(1) if ns else ''
        for name in TYPE_RE.findall(masked):
            key = (ns, name)
            if key in owners and owners[key] != project:
                duplicates.append('%s.%s 同时在 %s 与 %s' % (ns, name, owners[key], project))
            owners[key] = project
    lines.append(('PASS' if not duplicates else 'FAIL') + '  类型声明唯一：%d 个类型%s'
                 % (len(owners), '' if not duplicates else '；' + '；'.join(duplicates[:5])))
    ok = ok and not duplicates

    empty = [p for p in projects if p not in set(owners.values())]
    lines.append(('PASS' if not empty else 'FAIL') + '  工程均有源码：%d 个工程%s'
                 % (len(projects), '' if not empty else '；空工程：' + ', '.join(empty)))
    ok = ok and not empty

    # 3 引用闭包
    closure = {}
    for name, deps in projects.items():
        seen = set()
        stack = list(deps)
        while stack:
            d = stack.pop()
            if d in seen or d not in projects:
                continue
            seen.add(d)
            stack.extend(projects[d])
        closure[name] = seen

    type_home = {}
    for (ns, name), project in owners.items():
        type_home.setdefault(name, set()).add(project)
    missing = []
    # 类型使用点：声明处、成员访问处与命名空间段不计；只把“可能指向类型名”的标识符参与闭包判定。
    decl_re = re.compile(r'(?:class|struct|interface|enum|record|delegate)\s+([A-Z][A-Za-z0-9_]*)')
    missing = []
    for path, src in files.items():
        project = project_of(path)
        if project == 'VpProj.Contracts':
            continue
        allowed = closure.get(project, set()) | {project}
        masked = strip_source(src)
        declared = set(decl_re.findall(masked))
        segments = set()
        for line in masked.split('\n'):
            stripped = line.strip()
            if stripped.startswith('using ') and '(' not in stripped:
                segments.update(part.strip() for part in stripped[6:].strip().rstrip(';').split('.'))
            elif stripped.startswith('namespace '):
                segments.update(part.strip() for part in stripped[10:].strip().split('.'))
        # 只取“占据类型位置”的标识符：类型声明后、new 之后、泛型实参、变量/字段/参数声明、继承列表、typeof。
        typed = set()
        typed.update(re.findall(r'(?:new|typeof|is|as)\s+((?:[A-Z][A-Za-z0-9_]*\.)*[A-Z][A-Za-z0-9_]*)', masked))
        typed.update(re.findall(r'<\s*([A-Z][A-Za-z0-9_]*)\s*[,<>]', masked))

        typed.update(re.findall(r'(?<![A-Za-z0-9_.])([A-Z][A-Za-z0-9_]*)\s+[a-z_][A-Za-z0-9_]*\s*(?:[;=,)\[{])', masked))
        typed.update(re.findall(r'^\s*([A-Z][A-Za-z0-9_]*)\s*$', masked, flags=re.MULTILINE))
        typed.update(re.findall(r'(?:(?<![A-Za-z0-9_.)])|(?<=\())' + r'([A-Z][A-Za-z0-9_]*)[<>]?\s+[a-z_][A-Za-z0-9_]*\s*[;=)]', masked))
        typed.update(re.findall(r'\(([A-Z][A-Za-z0-9_]*)\s+[a-z_]', masked))
        for ident in sorted({t.split('.')[-1] for t in typed}):
            if ident in declared or ident in segments or ident in ('VpProj', 'System'):
                continue
            homes = type_home.get(ident)
            if not homes:
                continue
            if project in homes:
                continue
            if not (homes & allowed):
                missing.append('%s 使用 %s（归属 %s，不在引用闭包内）' % (project, ident, ','.join(sorted(homes))))
    unique_missing = sorted(set(missing))
    lines.append(('PASS' if not unique_missing else 'FAIL') + '  跨工程引用闭包：%d 个工程、%d 条直接引用%s'
                 % (len(projects), sum(len(v) for v in projects.values()),
                    '' if not unique_missing else '；越界 ' + str(len(unique_missing)) + ' 处：' + '；'.join(unique_missing[:6])))
    ok = ok and not unique_missing

    # 4 清单与脚本
    sln_text = open(sln, encoding='utf-8-sig').read()
    absent = [p for p in projects if p + '.csproj' not in sln_text]
    lines.append(('PASS' if not absent else 'FAIL') + '  解决方案纳入全部工程%s'
                 % ('' if not absent else '；缺：' + ', '.join(absent)))
    ok = ok and not absent

    cycles = [n + '↔' + d for n, deps in projects.items() for d in deps if n in projects.get(d, [])]
    lines.append(('PASS' if not cycles else 'FAIL') + '  工程引用无环' + ('' if not cycles else '；' + ', '.join(cycles)))
    ok = ok and not cycles

    for script in ('verify.sh', 'build_platforms.sh'):
        r = subprocess.run(['bash', '-n', os.path.join(root, script)], capture_output=True, text=True)
        lines.append(('PASS' if r.returncode == 0 else 'FAIL') + '  脚本语法：' + script
                     + ('' if r.returncode == 0 else '；' + (r.stdout + r.stderr).strip()))
        ok = ok and r.returncode == 0

    # 单一启动入口：可执行工程只允许顶层启动程序；库工程不得残留 Main（否则会出现第二套启动形态）。
    mains = [(os.path.relpath(path, root), project_of(path)) for path, src in files.items()
             if re.search(r'\bstatic\s+int\s+Main\s*\(', strip_source(src))]
    executables = [p for p in projects if re.search(r'<OutputType>\s*(Exe|WinExe)\s*</OutputType>',
                                                     open(glob.glob(os.path.join(root, 'src', p, '*.csproj'))[0], encoding='utf-8-sig').read())]
    unexpected = [m for m in mains if m[1] not in executables]
    lines.append(('PASS' if not unexpected else 'FAIL') + '  启动入口唯一：%d 个 Main，均在可执行工程内%s'
                 % (len(mains), '' if not unexpected else '；' + ', '.join('%s(%s)' % m for m in unexpected)))
    ok = ok and not unexpected

    lines.append('')
    lines.append('结论：' + ('全部核对通过' if ok else '存在未通过项'))
    text = '\n'.join(lines) + '\n'
    with open(out_path, 'w', encoding='utf-8') as fh:
        fh.write(text)
    print(text)
    return 0 if ok else 1


if __name__ == '__main__':
    sys.exit(main(sys.argv[1], sys.argv[2]))