"""Replay the pinned Normal FanRamp service costs. This does not execute game code."""
import csv
import json
import math
from pathlib import Path
import sys

from audit_capacity import LEGACY, IMMEDIATE, TRIAL, TIMING, arm, need


def period_holds(costs, tps, overlap, poll_hz=None):
    # Nominal deadline is one interval after launch. Withholding the due
    # tick immediately after tick 11 leaves one more tick outside overlap.
    # A hook invoked only once tick 12 is due could still allow 12 wall
    # tick-periods without executing tick 12. A serialized owner permits zero.
    # The measured collection already includes Normal polling. Round ONLY
    # remaining positive waits to a frame grid starting at the hold, as a
    # sensitivity to delayed resumption, not a measured polling cost.
    def hold(cost):
        excess = max(0.0, cost - overlap * 1000 / tps)
        if not poll_hz:
            return excess
        return math.ceil(excess * poll_hz / 1000) * 1000 / poll_hz

    return [hold(cost) for cost in costs]


def replay(costs, tps, overlap, poll_hz=None):
    holds = period_holds(costs, tps, overlap, poll_hz)
    # 224's repeating 12-tick service model excludes the six-tick startup.
    waits = holds[1:]
    ticks = 12 * len(waits)
    recurring = ticks * 1000 / tps + sum(waits)
    # Finite coverage is different. Accumulate six ticks before launch one.
    # Each of the first 39 services can overlap only the following interval.
    # Drain service 40 at the terminal cursor, with no invented future ticks.
    total_ticks = 6 + ticks
    final = period_holds(costs[-1:], tps, 0, poll_hz)[0]
    elapsed = total_ticks * 1000 / tps + sum(holds[:-1]) + final
    return dict(repeatedTPS=ticks * 1000 / recurring,
                repeatedHz=1000 * len(waits) / recurring,
                waitCount=sum(w > 0 for w in waits), waitMs=sum(waits),
                p95WaitMs=sorted(waits)[math.ceil(.95 * len(waits)) - 1],
                maxWaitMs=max(waits), entryHoldMs=holds[0], finalDrainMs=final,
                elapsedMs=elapsed, finiteTPS=total_ticks * 1000 / elapsed)


def event_cost(costs, tps, offset):
    # Sensitivity only. Move four changes inside intervals following launches
    # 8/16/24/32. Wait for the previous owner, then finish the exact old-input
    # tail before allowing the event. The remaining span ends on the old grid.
    # Use one ordinary median service per extra projection, not a measured tail.
    from statistics import median
    nominal = replay(costs, tps, 12, 60)['elapsedMs']
    previous = [costs[i-1] for i in (8,16,24,32)]
    earlier = sum(period_holds(previous, tps, offset, 60)) - sum(period_holds(previous, tps, 12, 60))
    tail = period_holds([median(costs[1:-1])], tps, 0, 60)[0]
    return dict(offset=offset, earlierHoldMs=earlier, extraProjectionMs=4*tail,
                finiteTPS=474000/(nominal+earlier+4*tail))


def compare(root):
    recorded = arm(root, root.name == LEGACY)
    with (root / 'result/elapsed-probe.csv').open(encoding='utf-8-sig') as stream:
        costs = [1000 * (int(r[4]) - int(r[1])) / int(r[5]) for r in csv.reader(stream)]
    need(len(costs) == 40 and recorded['nominalTicks'] == 474, 'service coverage')
    report = dict(entryMs=costs[0], lastMs=costs[-1], observedTPS=recorded['observedTPS'],
                  observedHz=recorded['observedHz'], lateCycles=recorded['lateCycles'],
                  sourceTicks=recorded['sourceTicks'], nominalTicks=recorded['nominalTicks'])
    for speed, reference in recorded['all12']['capacity'].items():
        tests = {key: replay(costs, speed, overlap, fps)
                 for key, overlap, fps in [('deadline', 12, None), ('deadline60', 12, 60),
                                          ('deadline30', 12, 30), ('preTick', 11, None),
                                          ('preTick60', 11, 60), ('preTick30', 11, 30),
                                          ('serialized', 0, None)]}
        need(math.isclose(tests['deadline']['repeatedTPS'], reference['barrierTPS'])
             and tests['deadline']['waitCount'] == 39 - reference['within'],
             '224 deadline control')
        need(math.isclose(tests['serialized']['elapsedMs'], 474000 / speed + sum(costs)),
             'serialized coverage')
        for key in ('repeatedTPS', 'finiteTPS'):
            need(speed + 1e-9 >= tests['deadline'][key] >= tests['preTick'][key] >=
                 tests['serialized'][key], 'overlap ordering')
            for model in ('deadline', 'preTick'):
                need(tests[model][key] >= tests[model+'60'][key] >= tests[model+'30'][key],
                     'resumption ordering')
        if root.name == TIMING:
            tests['midInterval'] = event_cost(costs, speed, 6)
            need(tests['midInterval']['finiteTPS'] < tests['deadline60']['finiteTPS'],
                 'extra event work')
        report[speed] = tests
    return report


if __name__ == '__main__':
    need(period_holds([0., 199., 200., 201.], 60, 12) == [0., 0., 0., 1.], 'no banking')
    need(period_holds([200., 201.], 60, 12, 60) == [0., 1000/60], 'frame rounding')
    base = Path(sys.argv[1])
    print(json.dumps({label: compare(base / name) for label, name in
                      [('legacy', LEGACY), ('original', IMMEDIATE),
                       ('full', TRIAL), ('timing', TIMING)]}, indent=2, allow_nan=False))
