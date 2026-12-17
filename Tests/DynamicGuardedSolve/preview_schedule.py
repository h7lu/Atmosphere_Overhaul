"""Independent exact-rational schedule/fixture preview, not C# execution."""
from fractions import Fraction as F


def preview(total, sor, coarse):
    boundaries = [4, 8, 12, 16, 20, total - 1]
    coarse_sweeps = [8, 16, total] if coarse else []
    # Independent global sweep loop: no C window logic.
    x, beta, rhs, p, q = F(1), F(0), F(3), F(0), F(0)
    epoch = 1
    updates, corrections, epochs = [], [], []
    for sweep in range(1, total + 1):
        p = rhs / (2 + beta + 2*x + 2)
        q = q + F(1, 2)*(F(1, 2) - q) if sor else F(1, 2)
        epochs.append(epoch)
        if sweep in coarse_sweeps:
            q = F(1, 2)
            corrections.append(sweep)
        if sweep in boundaries:
            if sweep == 4:
                x = F(1, 2)
                rhs -= (x - 1)*F(-7, 2)
                assert rhs == F(5, 4)
                epoch += 1
            if sweep == total - 1:
                assert p == F(1, 4)
                beta = F(3)
                epoch += 1
            updates.append((sweep, epoch))
    assert updates == list(zip(boundaries, [2, 2, 2, 2, 2, 3]))
    assert corrections == coarse_sweeps
    assert epochs == [1]*4 + [2]*(total-5) + [3]
    assert p == F(5, 32) and 2*p == F(5, 16)
    # The held old field at the last update is not a solution of the new
    # represented two-port system: residual magnitude = |1.25 - 8*.25|.
    assert abs(rhs - (2 + beta + 2*x + 2)*F(1, 4)) == F(3, 4)
    print(f'{"SOR" if sor else "Jacobi"}{total} coarse={coarse}: '
          f'updates={[k for k,_ in updates]} corrections={corrections} '
          f'final={float(p)} flow={float(2*p)} epoch={epoch}')


if __name__ == '__main__':
    for total, sor in ((23, False), (24, True)):
        for coarse in (False, True):
            preview(total, sor, coarse)
    print('4/4 exact-rational schedule previews passed (not managed or Native execution)')
