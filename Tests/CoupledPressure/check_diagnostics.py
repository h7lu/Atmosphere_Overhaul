"""Validate AO native coupled diagnostic exports. Standard library only.
This is a log consistency/acceptance check, not a full physical validation.
"""
import argparse
import json
import math
from collections import Counter
from pathlib import Path

STATUSES = ('Skipped', 'AlreadyConverged', 'Rejected', 'Accepted', 'Error')


def validate(data, *, projected_limit=1e-6, flow_limit=1e-12,
             pressure_limit=1e-6, require_accepted=True, fixed_sweeps=None, expected_mode=None):
    errors, warnings = [], []

    def check(condition, message):
        if not condition:
            errors.append(message)

    def number(x):
        return type(x) in (int, float) and math.isfinite(x)

    def at_most(x, bound, name):
        check(number(x) and 0 <= x <= bound, f'{name}: {x!r}, limit {bound:g}')

    def close(a, b, name, abs_tol=1e-10):
        check(number(a) and number(b) and math.isclose(a, b, rel_tol=1e-9, abs_tol=abs_tol),
              f'{name}: {a!r} != {b!r}')

    check(data['schema'] == 'ao.coupled-diagnostics.v1', 'unsupported schema')
    s = data['summary']
    samples = data['samples']
    count = s['completedCoupledSolves']
    every, cap = data['sampleEvery'], data['sampleCapacity']
    if not (type(count) is int and count > 0 and type(every) is int and every > 0 and type(cap) is int and cap > 0):
        return errors + ['invalid/empty session or sampling settings'], warnings
    expected = ([1] if every > 1 else []) + list(range(every, count + 1, every))
    check(s['sampledSolves'] == len(expected), 'unexpected sampled count')
    check(s['retainedSamples'] == len(samples) == min(cap, len(expected)), 'retention count mismatch')
    check([v['solve'] for v in samples] == expected[-cap:], 'missing/duplicate/out-of-order sample')
    check(s.get('failedCoupledSolves', 0) == 0, 'failed coupled solves')
    check(s['invalidSamples'] == 0, 'invalid final samples')
    check(s['recordedSamples'] == s['sampledSolves'], 'missing final recording')
    totals = s['coarseOutcomes']
    for k in STATUSES:
        check(type(totals[k]) is int and totals[k] >= 0, f'invalid {k} count')
    check(totals['Error'] == 0, 'coarse errors')
    if expected_mode == 'RhsOnly':
        require_accepted = False
        check(sum(totals.values()) == 0, 'RHS-only session has coarse outcomes')
    if require_accepted:
        check(totals['Accepted'] > 0, 'no accepted coarse correction')
    if totals['Accepted']:
        at_most(s['maxAcceptedProjectedResidualAfter'], projected_limit, 'summary projected residual')
        at_most(s['maxAcceptedShiftPa'], 20000 + 1e-7, 'summary pressure shift')
        v = s['minAcceptedRelaxation']
        check(number(v) and 0 < v <= 1, 'invalid summary relaxation')
    for k, limit in [('maxSampledRecordedFlowGapSolverUnits', flow_limit),
                     ('maxSampledRecordedPortPressureGapPa', pressure_limit)]:
        at_most(s[k], limit, k)
    for k in ('Skipped', 'Rejected'):
        if totals[k]:
            warnings.append(f'{k}: {totals[k]}; inspect reasons and pressure response')
    observed = Counter()
    for sample in samples:
        tag = f"solve {sample['solve']}"
        check(sample.get('validFinalSample') is True and sample.get('recorded') is True, tag + ': invalid/unrecorded')
        if sample.get('validFinalSample') is not True:
            continue
        sweeps = sample['sweeps']
        mode = sample['mode']
        check(mode in ('CoupledCoarse', 'RhsOnly'), tag + ': unexpected mode')
        if expected_mode is not None:
            check(mode == expected_mode, tag + ': wrong solver mode')
        check(sample['localSolver'] in ('SOR', 'Jacobi'), tag + ': unexpected local solver')
        if fixed_sweeps is not None:
            check(sweeps == fixed_sweeps, tag + ': wrong sweep count')
        if require_accepted:
            check(mode == 'CoupledCoarse', tag + ': mixed/non-coarse path')
        schedule = list(range(8, sweeps + 1, 8))
        if sweeps > 0 and sweeps % 8:
            schedule.append(sweeps)
        corrections = sample['corrections']
        check([c['sweep'] for c in corrections] == (schedule if mode == 'CoupledCoarse' else []), tag + ': coarse schedule')
        for c in corrections:
            status = c['status']
            observed[status] += 1
            check(status in STATUSES, tag + ': unknown status')
            if status != 'Accepted':
                continue
            before, after = c['projectedResidualBefore'], c['projectedResidualAfter']
            check(number(before) and number(after) and 0 <= after < before, tag + ': nondecreasing residual')
            at_most(after, projected_limit, tag + ': projected residual')
            at_most(c['maxShiftPa'], 20000 + 1e-7, tag + ': max shift')
            check(1 <= c['trials'] <= 8 and 0 < c['relaxation'] <= 1, tag + ': trial/relaxation')
            details = c['groupDetails']
            check(len(details) == c['groups'] > 0, tag + ': group detail count')
            close(math.hypot(*(g['signedResidualBefore'] for g in details)), before, tag + ': projected before norm')
            close(math.hypot(*(g['signedResidualAfter'] for g in details)), after, tag + ': projected after norm')
            close(max(abs(g['nominalShiftPa']) for g in details), c['maxShiftPa'], tag + ': group shift')
        for k, limit in [('recordedFlowGapSolverUnits', flow_limit), ('recordedPortPressureGapPa', pressure_limit)]:
            at_most(sample[k], limit, tag + ': ' + k)
        scale = sample['fPerQ']
        check(number(scale) and scale > 0, tag + ': invalid FPerQ')
        ports = sample['ports']
        check(len(ports) == min(sample['portCount'], data['portDetailLimit']), tag + ': port count')
        gaps, lagged = [], []
        for p in ports:
            exact, recorded, lag = (p[k] for k in ('exactFlowSolverUnits', 'recordedFlowSolverUnits', 'preFinalLaggedFlowSolverUnits'))
            check(all(number(x) for x in (exact, recorded, lag, p['absolutePressurePa'])), tag + ': nonfinite port')
            gap = abs(exact - recorded)
            at_most(gap, flow_limit, tag + ': per-port recorded flow gap')
            gaps.append(gap); lagged.append(abs(exact - lag))
            close(exact / scale, p['exactFlowM3PerSec'], tag + ': exact flow scaling')
            close(recorded / scale, p['recordedFlowM3PerSec'], tag + ': recorded flow scaling')
        # Even a truncated detail list supplies a lower bound on the aggregate.
        check(max(gaps, default=0) <= sample['recordedFlowGapSolverUnits'] + 1e-15, tag + ': understated recorded gap')
        if len(ports) == sample['portCount']:
            close(max(gaps, default=0), sample['recordedFlowGapSolverUnits'], tag + ': recorded gap')
            close(max(lagged, default=0), sample['preFinalLaggedFlowGapSolverUnits'], tag + ': lagged gap')
        # Lagged gap need not be zero: it is NOT the recording error.
        for r in [sample['finalCellResidual']] + sample['finalGroupResiduals']:
            check(r['cells'] > 0 and r['nonfiniteCells'] == 0, tag + ': invalid cells')
            check(number(r['rms']) and r['rms'] >= 0, tag + ': invalid RMS')
            check(number(r['signedSum']), tag + ': invalid signed sum')
            check(all(number(r[k]) for k in ('minAbsolutePressurePa','meanAbsolutePressurePa','maxAbsolutePressurePa')), tag + ': nonfinite pressure')
            check(r['minAbsolutePressurePa'] <= r['meanAbsolutePressurePa'] <= r['maxAbsolutePressurePa'], tag + ': pressure range')
        if corrections and corrections[-1]['status'] == 'Accepted':
            detail = {g['component']: g for g in corrections[-1]['groupDetails']}
            final = {g['component']: g for g in sample['finalGroupResiduals']}
            check(detail.keys() == final.keys(), tag + ': final group membership')
            for g in detail.keys() & final.keys():
                check(detail[g]['cells'] == final[g]['cells'], tag + ': final group cell count')
                close(detail[g]['signedResidualAfter'], final[g]['signedSum'], tag + ': final projected/cell sum', 1e-8)
        if sample['nozzlePumps']:
            warnings.append(tag + ': cell residual excludes nozzle response')
    for k in STATUSES:
        check(observed[k] <= totals[k], f'{k}: sampled count exceeds session total')
    if fixed_sweeps is not None and require_accepted:
        expected_corrections = count * ((fixed_sweeps + 7) // 8)
        check(sum(totals.values()) == expected_corrections, 'session correction count mismatch')
    return errors, warnings


def main():
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument('json_file', type=Path)
    p.add_argument('--sweeps', type=int, default=None)
    p.add_argument('--projected-limit', type=float, default=1e-6, help='empirical reference gate, not universal tolerance')
    p.add_argument('--allow-no-coarse', action='store_true', help='allow RHS-only or sessions with no accepted correction')
    p.add_argument('--mode', choices=('RhsOnly', 'CoupledCoarse'), help='require the specified mode in every retained sample')
    a = p.parse_args()
    try:
        data = json.loads(a.json_file.read_text(encoding='utf-8-sig'))
        errors, warnings = validate(data, fixed_sweeps=a.sweeps, projected_limit=a.projected_limit, require_accepted=not a.allow_no_coarse, expected_mode=a.mode)
    except (OSError, ValueError, KeyError, TypeError, ArithmeticError, AttributeError) as ex:
        print('FAIL: invalid input:', ex)
        return 1
    for msg in warnings: print('WARN:', msg)
    for msg in errors: print('FAIL:', msg)
    print(f"{'FAIL' if errors else 'PASS'}: {len(data['samples'])} retained samples; {data['summary']['completedCoupledSolves']} completed solves; {len(errors)} failed checks")
    return int(bool(errors))

if __name__ == '__main__':
    raise SystemExit(main())
