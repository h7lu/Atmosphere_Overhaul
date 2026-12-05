"""Synthetic schema fixtures: prove the checker rejects known regressions."""
import unittest
from check_diagnostics import validate


def fixture():
    correction = {'sweep': 8, 'status': 'Accepted', 'groups': 1, 'trials': 1,
                  'projectedResidualBefore': .5, 'projectedResidualAfter': 1e-8,
                  'relaxation': 1, 'maxShiftPa': 2, 'groupDetails': [
                      {'component': 1, 'cells': 1, 'signedResidualBefore': .5,
                       'signedResidualAfter': 1e-8, 'nominalShiftPa': 2}]}
    residual = {'cells': 1, 'nonfiniteCells': 0, 'signedSum': 1e-8, 'rms': 1e-8,
                'minAbsolutePressurePa': 100000, 'meanAbsolutePressurePa': 100000,
                'maxAbsolutePressurePa': 100000}
    sample = {'solve': 1, 'validFinalSample': True, 'recorded': True, 'sweeps': 8,
              'mode': 'CoupledCoarse', 'localSolver': 'SOR', 'nozzlePumps': 0,
              'corrections': [correction], 'recordedFlowGapSolverUnits': 0,
              'recordedPortPressureGapPa': 0, 'preFinalLaggedFlowGapSolverUnits': .2,
              'portCount': 1, 'fPerQ': .1, 'ports': [{'absolutePressurePa': 100000,
              'exactFlowSolverUnits': .2, 'recordedFlowSolverUnits': .2,
              'preFinalLaggedFlowSolverUnits': 0, 'exactFlowM3PerSec': 2,
              'recordedFlowM3PerSec': 2}], 'finalCellResidual': residual,
              'finalGroupResiduals': [dict(residual, component=1)]}
    return {'schema': 'ao.coupled-diagnostics.v1', 'sampleEvery': 10, 'sampleCapacity': 64,
            'portDetailLimit': 32, 'summary': {'completedCoupledSolves': 1,
            'sampledSolves': 1, 'retainedSamples': 1, 'invalidSamples': 0, 'recordedSamples': 1,
            'coarseOutcomes': {'Skipped': 0, 'AlreadyConverged': 0, 'Rejected': 0, 'Accepted': 1, 'Error': 0},
            'maxAcceptedProjectedResidualAfter': 1e-8, 'maxAcceptedShiftPa': 2,
            'minAcceptedRelaxation': 1, 'maxSampledRecordedFlowGapSolverUnits': 0,
            'maxSampledRecordedPortPressureGapPa': 0}, 'samples': [sample]}


class DiagnosticTests(unittest.TestCase):
    def test_nonzero_lagged_gap_is_valid(self):
        self.assertEqual(validate(fixture(), fixed_sweeps=8)[0], [])

    def test_bad_recorded_flow(self):
        d = fixture(); d['samples'][0]['recordedFlowGapSolverUnits'] = .2
        self.assertTrue(validate(d, fixed_sweeps=8)[0])

    def test_truncated_ports_still_validate_each_gap(self):
        d = fixture(); s = d['samples'][0]; s['portCount'] = 33
        s['ports'] = [dict(s['ports'][0]) for _ in range(32)]
        self.assertEqual(validate(d, fixed_sweeps=8)[0], [])
        s['ports'][0].update(recordedFlowSolverUnits=.1, recordedFlowM3PerSec=1)
        self.assertTrue(any('per-port recorded flow gap' in e for e in validate(d)[0]))

    def test_required_rhs_only_mode(self):
        d = fixture()
        self.assertTrue(validate(d, expected_mode='RhsOnly')[0])
        s = d['samples'][0]; s.update(mode='RhsOnly', corrections=[], finalGroupResiduals=[])
        d['summary']['coarseOutcomes']['Accepted'] = 0
        self.assertEqual(validate(d, expected_mode='RhsOnly', fixed_sweeps=8)[0], [])
        self.assertTrue(validate(d, expected_mode='CoupledCoarse', require_accepted=False)[0])

    def test_failed_attempt_is_explicit_error(self):
        d = fixture(); d['summary']['failedCoupledSolves'] = 1
        self.assertIn('failed coupled solves', validate(d)[0])

    def test_non_decreasing_residual(self):
        d = fixture(); d['samples'][0]['corrections'][0]['projectedResidualBefore'] = 1e-9
        self.assertTrue(validate(d, fixed_sweeps=8)[0])

    def test_bad_schedule(self):
        d = fixture(); d['samples'][0]['corrections'][0]['sweep'] = 7
        self.assertTrue(validate(d, fixed_sweeps=8)[0])

    def test_error(self):
        d = fixture(); d['summary']['coarseOutcomes']['Error'] = 1
        self.assertTrue(validate(d, fixed_sweeps=8)[0])

    def test_missing_sample(self):
        d = fixture(); d['samples'] = []
        self.assertTrue(validate(d, fixed_sweeps=8)[0])

    def test_truncated_history(self):
        d = fixture(); d['sampleCapacity'] = 1
        d['summary'].update(completedCoupledSolves=10, sampledSolves=2, recordedSamples=2)
        d['summary']['coarseOutcomes']['Accepted'] = 10
        d['samples'][0]['solve'] = 10
        self.assertEqual(validate(d, fixed_sweeps=8)[0], [])

    def test_final_sum_mismatch(self):
        d = fixture(); d['samples'][0]['finalGroupResiduals'][0]['signedSum'] = .01
        self.assertTrue(validate(d, fixed_sweeps=8)[0])


if __name__ == '__main__':
    unittest.main()
