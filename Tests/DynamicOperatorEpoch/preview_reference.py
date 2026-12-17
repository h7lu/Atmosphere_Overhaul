"""Independent small-system preview, not execution of the C# implementation.
Run with Python 3 + NumPy: python Tests/DynamicOperatorEpoch/preview_reference.py
"""
import numpy as np

ACTIVE = np.array([6, 7, 8, 11, 12, 13, 16, 17, 18])
PORTS = np.array([7, 7, 8, 16, 18])
P = np.unique(PORTS)
S = (ACTIVE[:, None] == PORTS).astype(float)
Z = np.column_stack([np.isin(ACTIVE, g) for g in ([6, 7, 11, 12, 16, 17], [8, 13, 18])]).astype(float)
Y = np.zeros((5, 5)); Y[:3, :3] = 12 * np.eye(3) - 4; Y[3:, 3:] = [[2, -2], [-2, 2]]
IDX = np.searchsorted(ACTIVE, P)
f32 = np.float32


def grid():
    x, z, alpha, beta, pn, rhs, p = (np.zeros(25, dtype=f32) for _ in range(7))
    for c in ACTIVE:
        alpha[c] = .5; pn[c] = (c % 3 - 1) * .125; rhs[c] = (c % 4 - 2) * .0625
        p[c] = (c % 5 - 2) * .125
        if c % 5 < 3: x[c] = 1
        if c // 5 < 3: z[c] = 1
    x[5] = .5
    return x, z, alpha, beta, pn, rhs, p


def matrices(x, z, alpha, beta, pn, rhs):
    a = np.zeros((9, 9))
    for i, c in enumerate(ACTIVE):
        a[i, i] = x[c-1] + x[c] + z[c-5] + z[c] + alpha[c] + beta[c]
        for offset, face in ((1, x[c]), (5, z[c])):
            j = np.flatnonzero(ACTIVE == c+offset)
            if len(j): a[i, j[0]] = a[j[0], i] = -face
    return a, a + S @ Y @ S.T, rhs[ACTIVE].astype(float) + alpha[ACTIVE].astype(float) * pn[ACTIVE]


def energy(b, r, d):
    return float(d @ (.5 * b @ d - r))


def sweep(x, z, alpha, beta, pn, rhs, p, sor):
    a, b, q = matrices(x, z, alpha, beta, pn, rhs)
    # Preview native arithmetic and float32 stores, then use independent dense solve.
    p = p.copy()
    for color in ([0, 1] if sor else [-1]):
        read = p if sor else p.copy()
        for i, c in enumerate(ACTIVE):
            if c in P or (color >= 0 and (c % 5 + c // 5) % 2 != color): continue
            gs = (rhs[c] + alpha[c]*pn[c] + read[c-1]*x[c-1] + read[c+1]*x[c] + read[c-5]*z[c-5] + read[c+5]*z[c]) / f32(a[i, i])
            p[c] = read[c] + f32(1.25)*(gs-read[c]) if sor else gs
    old = p[ACTIVE].astype(float); r = q - b @ old
    d = np.linalg.solve(b[np.ix_(IDX, IDX)], r[IDX]); p[P] = (old[IDX] + d).astype(f32)
    block_energy = energy(b, r, p[ACTIVE].astype(float)-old)
    old = p[ACTIVE].astype(float); r = q - b @ old
    d = np.linalg.solve(Z.T @ b @ Z, Z.T @ r); p[ACTIVE] = (old + Z @ d).astype(f32)
    coarse_energy = energy(b, r, p[ACTIVE].astype(float)-old)
    assert block_energy < 0 and coarse_energy < 0
    assert np.max(np.abs(p))*12 < 2000 and np.max(np.abs(Y @ p[PORTS])) < 200
    return p, block_energy, coarse_energy


def main():
    for sor in (False, True):
        for sky in (False, True):
            x,z,alpha,beta,pn,rhs,p = grid()
            p,e0,c0 = sweep(x,z,alpha,beta,pn,rhs,p,sor)
            _,old,q0 = matrices(x,z,alpha,beta,pn,rhs)
            if sky: beta[7] = .375
            else:
                x[7] = .25; rhs[7] += .375; rhs[8] -= .375
                assert rhs[7]+rhs[8] == -.0625
            _,new,q1 = matrices(x,z,alpha,beta,pn,rhs)
            r0 = q0-old@p[ACTIVE]; r1 = q1-new@p[ACTIVE]
            assert not np.array_equal(r0,r1)
            stale = np.max(np.abs(np.linalg.solve(new,r1)-np.linalg.solve(old,r1)))
            assert stale > 1e-6
            p,e1,c1 = sweep(x,z,alpha,beta,pn,rhs,p,sor)
            print(f'{"SOR" if sor else "Jacobi"} {"sky" if sky else "face/RHS"}: '
                  f'block {e0:.9g}/{e1:.9g}, coarse {c0:.9g}/{c1:.9g}, stale {stale:.9g}')
    print('4/4 independent Python fixture previews passed (not managed or Native execution)')


if __name__ == '__main__':
    main()
