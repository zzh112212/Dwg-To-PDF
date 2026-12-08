# -*- coding: utf-8 -*-
"""DwgToPdf 经验库校验工具（兼容 dev-lessons 的 view / check / toc / stats 工作流）。

按 experiences/说明.txt 的既定规范实现：
  · 条目行：### GEN-XXX-001 · 标题 / ### PRJ-005 · 标题（标题行尾 (draft) = 草稿）
  · 正文三要素：**问题** / **原因** / **解决**（**验证** 可选）
  · 目录表由 toc 原位重建，禁止手工编辑
  · 单文件 experiences/lessons.md；所有读写字节级保留 CRLF 与 BOM

用法（从任意工作目录）：
  python 工具脚本/lessons.py view
  python 工具脚本/lessons.py check
  python 工具脚本/lessons.py toc
  python 工具脚本/lessons.py stats
  python 工具脚本/lessons.py check --file <其它路径>
"""
import argparse
import json
import re
import sys
from datetime import datetime
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
DEFAULT_FILE = ROOT / 'experiences' / 'lessons.md'
DEFAULT_USAGE = ROOT / 'experiences' / 'lessons_usage.jsonl'

ENTRY_RE = re.compile(r'^### ((?:GEN-[A-Z]{3,4}-\d{3}|PRJ-\d{3})) · (.+?)\s*$')
TOC_ROW_RE = re.compile(r'^\| ((?:GEN-[A-Z]{3,4}-\d{3}|PRJ-\d{3})) \| ([^|]+?) \|')

SECTION_BY_PREFIX = (
    ('GEN-WIN', '通用·Windows/.NET 开发'),
    ('GEN-GIT', '通用·Git 版本控制'),
    ('GEN-DOC', '通用·文档与结论时效'),
    ('GEN-PERF', '通用·性能标定'),
    ('PRJ', '专用·本项目'),
)


def load(path):
    raw = path.read_bytes()
    bom = b'\xef\xbb\xbf' if raw.startswith(b'\xef\xbb\xbf') else b''
    text = raw[len(bom):].decode('utf-8').replace('\r\n', '\n')
    return bom, text


def save(path, bom, text):
    data = bom + text.replace('\n', '\r\n').encode('utf-8')
    assert data.count(b'\r\n') == data.count(b'\n'), 'CRLF 校验失败'
    path.write_bytes(data)


def parse(text):
    lines = text.split('\n')
    entries = []
    for i, line in enumerate(lines):
        m = ENTRY_RE.match(line)
        if m:
            entries.append({'line': i, 'id': m.group(1), 'title': m.group(2).strip()})
    for k, e in enumerate(entries):
        end = entries[k + 1]['line'] if k + 1 < len(entries) else len(lines)
        e['body'] = '\n'.join(lines[e['line']:end])
    return lines, entries


def all_heading3(lines):
    return [(i + 1, l) for i, l in enumerate(lines) if l.startswith('### ')]


def known_sections(lines):
    known = {}
    for l in lines:
        m = TOC_ROW_RE.match(l)
        if m:
            known[m.group(1)] = m.group(2).strip()
    return known


def infer_section(id_, known):
    if id_ in known:
        return known[id_]
    if id_.startswith('GEN-TEST'):
        n = int(id_.split('-')[-1])
        return '通用·Git 版本控制' if 5 <= n <= 8 else '通用·测试设计'
    for prefix, name in SECTION_BY_PREFIX:
        if id_.startswith(prefix):
            return name
    return '未知'


def toc_ids(lines):
    ids = []
    in_toc = False
    for l in lines:
        if l.strip() == '## 目录':
            in_toc = True
            continue
        if in_toc and l.startswith('## '):
            break
        if in_toc:
            m = TOC_ROW_RE.match(l)
            if m:
                ids.append(m.group(1))
    return ids


def log_usage(path, event, file_path):
    rec = {
        'ts': datetime.now().strftime('%Y-%m-%d %H:%M:%S'),
        'event': event,
        'file': str(file_path).replace('/', '\\'),
        'exists': file_path.exists(),
    }
    line = json.dumps(rec, ensure_ascii=False).encode('utf-8')
    old = path.read_bytes() if path.exists() else b''
    if old and not old.endswith(b'\n'):
        old += b'\n'
    path.write_bytes(old + line + b'\n')


def cmd_view(path, usage):
    bom, text = load(path)
    _, entries = parse(text)
    print('经验库：%s' % path)
    for e in entries:
        tag = ' [草稿]' if e['title'].endswith('(draft)') else ''
        print('  %-14s %s%s' % (e['id'], e['title'], tag))
    print('共 %d 条' % len(entries))
    log_usage(usage, 'view', path)
    return 0


def cmd_check(path, usage):
    bom, text = load(path)
    lines, entries = parse(text)
    errors = []

    for ln, line in all_heading3(lines):
        if not ENTRY_RE.match(line):
            errors.append('第 %d 行不是合法条目行：%s' % (ln, line[:80]))

    seen = {}
    for e in entries:
        if e['id'] in seen:
            errors.append('ID 重复：%s（第 %d 行与第 %d 行）' % (e['id'], seen[e['id']] + 1, e['line'] + 1))
        seen[e['id']] = e['line']
        for key in ('**问题**', '**原因**', '**解决**'):
            if key not in e['body']:
                errors.append('%s 缺少 %s' % (e['id'], key))

    toc = toc_ids(lines)
    entry_ids = [e['id'] for e in entries]
    if sorted(toc) != sorted(entry_ids):
        missing = sorted(set(entry_ids) - set(toc))
        extra = sorted(set(toc) - set(entry_ids))
        if missing:
            errors.append('目录表缺少：' + ', '.join(missing) + '（请跑 toc）')
        if extra:
            errors.append('目录表多出：' + ', '.join(extra) + '（请跑 toc）')
    if len(toc) != len(set(toc)):
        errors.append('目录表存在重复 ID')

    log_usage(usage, 'check', path)
    print('check：共 %d 条，目录表 %d 行' % (len(entries), len(toc)))
    if errors:
        for e in errors:
            print('  [FAIL] ' + e)
        print('check FAILED（%d 项）' % len(errors))
        return 1
    print('check OK（格式 / 三要素 / ID 唯一 / 目录表一致）')
    return 0


def cmd_toc(path, usage):
    bom, text = load(path)
    lines, entries = parse(text)
    known = known_sections(lines)

    try:
        start = next(i for i, l in enumerate(lines) if l.strip() == '## 目录')
        end = next(i for i in range(start + 1, len(lines)) if lines[i].startswith('## '))
    except StopIteration:
        print('toc FAILED：找不到「## 目录」段或其结束位置')
        return 1

    stamp = datetime.now().strftime('%Y-%m-%d %H:%M')
    block = [
        '## 目录',
        '',
        '> 自动生成，勿手改。按 ID/关键词定位条目后精读三要素。',
        '> 最近更新：%s | 共 %d 条' % (stamp, len(entries)),
        '',
        '| ID | 分区 | 标题 | 状态 |',
        '|---|---|---|---|',
    ]
    for e in entries:
        draft = e['title'].endswith('(draft)')
        title = e['title'][:-len('(draft)')].strip() if draft else e['title']
        title = title.replace('|', '\\|')
        block.append('| %s | %s | %s | %s |' % (
            e['id'], infer_section(e['id'], known), title, '草稿' if draft else '正式'))
    block.append('')

    lines[start:end] = block
    save(path, bom, '\n'.join(lines))
    log_usage(usage, 'toc', path)
    print('toc OK：目录表已按正文 %d 条原位重建（未手工编辑）' % len(entries))
    return 0


def cmd_stats(path, usage):
    if not usage.exists():
        print('暂无查阅记录：%s' % usage)
        return 0
    counts = {}
    last = []
    for raw in usage.read_bytes().decode('utf-8', errors='replace').splitlines():
        if not raw.strip():
            continue
        try:
            rec = json.loads(raw)
        except Exception:
            continue
        counts[rec.get('event', '?')] = counts.get(rec.get('event', '?'), 0) + 1
        last.append(rec)
    print('查阅/校验计数：%s' % usage)
    for k in sorted(counts):
        print('  %-8s %d 次' % (k, counts[k]))
    print('最近 5 条：')
    for rec in last[-5:]:
        print('  %s  %s' % (rec.get('ts'), rec.get('event')))
    return 0


def main():
    ap = argparse.ArgumentParser(description='DwgToPdf 经验库工具')
    ap.add_argument('command', choices=['view', 'check', 'toc', 'stats'])
    ap.add_argument('--file', default=str(DEFAULT_FILE), help='经验库路径（默认工作区根 experiences/lessons.md）')
    ap.add_argument('--usage', default=str(DEFAULT_USAGE), help='计数日志路径')
    args = ap.parse_args()
    path = Path(args.file)
    usage = Path(args.usage)
    if not path.exists():
        print('经验文件不存在：%s' % path)
        return 2
    return {
        'view': cmd_view, 'check': cmd_check, 'toc': cmd_toc, 'stats': cmd_stats,
    }[args.command](path, usage)


if __name__ == '__main__':
    sys.exit(main())
