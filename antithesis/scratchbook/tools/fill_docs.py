#!/usr/bin/env python3
"""Fill the report and briefing drafts' placeholders from the state file and saved run properties.

Usage: python3 antithesis/scratchbook/tools/fill_docs.py  (from the workspace root)
Reads antithesis/scratchbook/tools/{report,briefing}-draft.md, writes speedrun-report.md and
speedrun-briefing.md. Counts come from antithesis/scratchbook/logs/props-<purpose>-<n>.json.
"""
import json, os, re, datetime

SB = 'antithesis/scratchbook'
state = json.load(open(f'{SB}/speedrun-state.json'))
runs = [r for r in state['runs'] if r['purpose'] != 'debug']

DIGEST = {('setup', 1): 'setup-1', ('fix-verify', 'fixverify-duplicate-create-both-acknowledged'): 'fix-verify-1',
          ('fix-verify', 'fixverify-claim-acknowledged-for-two-clients'): 'fix-verify-2',
          ('fix-verify', 'fixverify-claim-only'): 'fix-verify-3'}

def digest_name(r):
    if r['purpose'] == 'fix-verify':
        return DIGEST[('fix-verify', r['variant'])]
    return f"{r['purpose']}-{r['n']}"

def props(r):
    p = f"{SB}/logs/props-{digest_name(r).replace('fix-verify', 'fixverify')}.json"
    if not os.path.exists(p):
        return None
    out = []
    for line in open(p):
        line = line.strip()
        if line.startswith('{'):
            out.append(json.loads(line))
    return out

def ce(ps, pattern):
    return sum(x.get('counterexample_count', 0) for x in ps if re.search(pattern, x['name']))

BUILD = {'current': 'current', 'fixverify-duplicate-create-both-acknowledged': 'fix check: duplicate create',
         'fixverify-claim-acknowledged-for-two-clients': 'fix check: both fixes', 'fixverify-claim-only': 'fix check: compare-exchange fix only'}
PLAIN = {
 '83c74c67': 'first boot of the 3-node cluster, network faults only',
 '53c427a2': 'first run of the Guarantee 1 tests, network faults only',
 '05fe1e66': 'adds the Guarantee 2 and 3 tests, network faults only',
 'd7115776': 'all six guarantees, network faults only',
 'a7e65424': 'first run with the full fault set',
 '7946ae76': 'full fault set, server data on volumes',
 '5bc42aa5': 'full fault set, after fixing a test-code mistake in the Guarantee 4 checker',
 'c519f419': 'checks the duplicate-create fix on its own',
 '247f5cfd': 'long run, full fault set',
 '8e638f56': 'long run, full fault set',
 '8efc22e8': 'full fault set, after improving the tests\' error handling',
 'cee80432': 'checks both fixes together',
 '562c5bc5': 'long run, full fault set, smaller documents and a 10 GB disk',
 'de3a573b': 'long run with both fixes, to look past the two findings',
 '9a47f548': 'long run, full fault set, coarser time steps (experiment)',
 '81c69667': 'long run without clock jumps or CPU throttling',
 '69e63630': 'checks the compare-exchange fix on its own',
}
PURPOSE = {'setup': 'setup check', 'iterate': 'test iteration', 'hunt': 'long hunt', 'fix-verify': 'fix check'}
FINDING = {'dup': '[duplicate create](#duplicate-create-both-acknowledged)', 'claim': '[double grant](#claim-acknowledged-for-two-clients)',
           'abort': 'server abort (unconfirmed)'}

DUP = r'more than one acknowledged cluster-wide open|names a different creator|creator differs from its acknowledged'
DUP_MAIN = r'^Always: Missed Always: account created by more than one acknowledged cluster-wide open$'
CLAIM = r'successful compare-exchange write returned an index or value other than its own|two acknowledged compare-exchange writes|second claim without a release'
CLAIM_MAIN = r'successful compare-exchange write returned an index or value other than its own'
ABORT = r'^No unexpected crashes: Raven.Server$'
SERVERR = r'unexpected server error during a cluster-wide transaction'

# iterate-7's client-side session-dispose errors (false-positives.md#session-disposed-with-abandoned-call)
SERR_FP = 8
rows = []; dup_other = []; dup_runs = []; claim_runs = []; abort_runs = []
dup_n = claim_n = abort_n = serr_n = 0
total_min = 0
for r in runs:
    rid = r['run_id'][:8]
    ps = props(r)
    total_min += r['minutes']
    res = []
    if ps is None:
        res.append('in progress' if r['status'] != 'completed' else 'completed')
    else:
        current = r['variant'] == 'current'
        d = ce(ps, DUP); c = ce(ps, CLAIM); a = ce(ps, ABORT); e = ce(ps, SERVERR)
        if d:
            res.append(FINDING['dup'])
            if current:
                m = ce(ps, DUP_MAIN); dup_n += m
                (dup_runs if m else dup_other).append(r)
        if c:
            res.append(FINDING['claim'])
            if current: claim_runs.append(r); claim_n += ce(ps, CLAIM_MAIN)
        if a:
            res.append(FINDING['abort']); abort_runs.append(r); abort_n += a
        if current:
            serr_n += e
        if r['variant'] == 'fixverify-claim-acknowledged-for-two-clients':
            res.insert(0, 'every guarantee held' if r['purpose'] == 'hunt' else 'every Guarantee 2 and 3 check held')
        if r['variant'] == 'fixverify-claim-only':
            res.insert(0, 'Guarantee 3 held; Guarantee 2 still broken by')
        if r['variant'] == 'fixverify-duplicate-create-both-acknowledged':
            res = ['Guarantee 2 still broken (probably through the double-grant path)'] + [x for x in res if x != FINDING['dup']]
        if not res:
            res.append('no guarantee broken' if r['purpose'] != 'setup' else 'cluster boots, setup checks pass')
    link = f"[`{rid}`]({r['report_url']})" if r.get('report_url') else f"`{rid}`"
    build = BUILD.get(r['variant'], r['variant'])
    note = PLAIN.get(rid, r.get('purpose_note', ''))
    rows.append(f"| {link} | {PURPOSE[r['purpose']]}: {note} | [{build}](#builds) | {r['minutes']} min | {'; '.join(res).replace('broken by; ', 'broken by ')} |")

run_table = "| Run | Purpose | Build | Length | Result |\n|---|---|---|---|---|\n" + "\n".join(rows)
links = dict(l.split(' ', 1) for l in open(f'{SB}/logs/report-links.txt').read().split('\n') if l.strip())
urls = {r['run_id'][:8]: r.get('report_url', '') for r in state['runs']}

def runlist(rs):
    return ', '.join(f"[`{r['run_id'][:8]}`]({r['report_url']})" for r in rs if r.get('report_url'))

hunts_cur = [r for r in runs if r['purpose'] == 'hunt' and r['variant'] == 'current']
used = state['budget']['run_hours']['used']
counts = {}
for r in runs:
    counts[r['purpose']] = counts.get(r['purpose'], 0) + 1
still = [r for r in runs if r['status'] != 'completed']
now = datetime.datetime.now(datetime.timezone.utc)
start = datetime.datetime.fromisoformat(state['budget']['started_at'].replace('Z', '+00:00'))

fp_text = open(f'{SB}/false-positives.md').read()
fp_count = len(re.findall(r'^- \*\*Classification:\*\* `false-positive`', fp_text, re.M))
suspect_count = len(re.findall(r'^- \*\*Classification:\*\* `suspect`', fp_text, re.M))
values = {
    'TOTAL_RUNS': str(len(runs)),
    'TOTAL_HOURS': f"{total_min/60:.1f}",
    'DUP_SEEN': f"{dup_n} failing checks of \"account created by more than one acknowledged cluster-wide open\", in {len(dup_runs)} runs on unpatched 7.2.7 ({runlist(dup_runs)})" + (f", plus {runlist(dup_other)} through the \"names a different creator\" check" if dup_other else ''),
    'CLAIM_SEEN': f"{claim_n} failing checks of \"successful compare-exchange write returned an index or value other than its own\", in {len(claim_runs)} runs on unpatched 7.2.7 ({runlist(claim_runs)})",
    'ABORT_SEEN': f"{abort_n} crashes in {len(abort_runs)} runs ({runlist(abort_runs)})",
    'SERVER_ERROR_COUNT': f"about {serr_n - SERR_FP} \"unexpected server error\" events across the runs on unpatched 7.2.7; those inspected were this message",
    'G5_NOTE': "with the final test setup; earlier convergence failures most likely came from a full simulated disk",
    'RUN_TABLE': run_table,
    'LOG_DUP1': links['DUP1'], 'LOG_DUP5': links['DUP5'], 'LOG_CLAIM': links['CLAIM'], 'LOG_ABORT': links['ABORT'],
    'STATUS': 'COMPLETE' if not still else 'COMPLETE (one run still in progress at writing; see below)',
    'END': now.strftime('%Y-%m-%d %H:%M UTC'),
    'RUN_COUNTS': f"{len(runs)} runs ({counts.get('setup',0)} setup, {counts.get('iterate',0)} iteration, {counts.get('hunt',0)} hunt, {counts.get('fix-verify',0)} fix check) plus 3 debugging sessions",
    'RUN_HOURS': f"{used:.1f}",
    'ELAPSED': f"{(now-start).total_seconds()/3600:.1f} h",
    'FP_COUNT': f"{fp_count} classified as false positives, {suspect_count} more as suspected harness problems",
    'STILL_RUNNING': ('\n'.join(f"- [`{r['run_id'][:8]}`]({r.get('report_url') or ''}): {r['purpose_note']}" for r in still) or 'None: every run had reported before the summary was written.'),
}
for doc, out in [('report-draft.md', 'speedrun-report.md'), ('briefing-draft.md', 'speedrun-briefing.md')]:
    s = open(f'{SB}/tools/{doc}').read()
    for k, v in values.items():
        s = s.replace('{{' + k + '}}', v)
    s = re.sub(r'\{\{URL_([0-9a-f]{8})\}\}', lambda m: urls.get(m.group(1), ''), s)
    left = re.findall(r'\{\{[A-Za-z0-9_]+\}\}', s)
    if left:
        print(out, 'unfilled:', left)
    open(out, 'w').write(s)
print({k: (v if len(v) < 120 else v[:120] + '…') for k, v in values.items() if k != 'RUN_TABLE'})
