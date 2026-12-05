"""Independent NumPy reference checks of the projected coarse correction.
Not a C# compile test or AO runtime replay. All matrix inputs are synthetic.
"""
import numpy as np

def check(n, groups, edges, port_cells, Y, alpha, beta, p, b, f0):
    Z = np.zeros((n, len(groups)))
    owner = np.full(n, -1, dtype=int)
    for i, cells in enumerate(groups):
        Z[cells, i] = 1
        owner[cells] = i
    A = np.diag(alpha + beta)
    for u, v, g in edges:
        A[u,u] += g; A[v,v] += g; A[u,v] -= g; A[v,u] -= g
    S = np.zeros((n,len(port_cells)))
    for j,c in enumerate(port_cells): S[c,j] = 1
    H = A + S @ Y @ S.T
    C = Z.T @ H @ Z
    # Mirror the implementation: sum mass weights, boundary faces, native Ys.
    M = np.zeros_like(C)
    for i,cells in enumerate(groups): M[i,i] += np.sum((alpha+beta)[cells])
    for u,v,g in edges:
        for c,d in [(u,v),(v,u)]:
            i,j=owner[c],owner[d]
            if i>=0 and j!=i:
                M[i,i]+=g
                if j>=0: M[i,j]-=g
    for i,c in enumerate(port_cells):
        for j,d in enumerate(port_cells):
            a,e=owner[c],owner[d]
            if a>=0 and e>=0: M[a,e]+=Y[i,j]
    np.testing.assert_allclose(M,C,atol=1e-12)
    r = Z.T @ (b-A@p-S@(f0+Y@S.T@p))
    delta = np.linalg.solve(M,r)
    p2 = p+Z@delta
    r2 = Z.T@(b-A@p2-S@(f0+Y@S.T@p2))
    np.testing.assert_allclose(r2,0,atol=1e-10)
    # AO uses float pressure arrays, so allow float quantization.
    p3=p2.astype(np.float32).astype(float)
    r3=Z.T@(b-A@p3-S@(f0+Y@S.T@p3))
    assert np.linalg.norm(r3)<np.linalg.norm(r)
    return np.linalg.norm(r),np.linalg.norm(r3)

if __name__=='__main__':
    # Two sealed groups, outside fixed. Two ports share one cell; nonzero boundary conductance.
    n=7; groups=[[0,1,2],[3,4,5]]; edges=[(0,1,1),(1,2,.7),(3,4,1),(4,5,.9),(2,3,.02),(5,6,.08)]
    ports=[0,0,4,6]; G=np.array([.02,.03,.04,.05]); Y=np.diag(G)-np.outer(G,G)/G.sum()
    a=np.full(n,.0003); beta=np.zeros(n); beta[-1]=.2
    p=np.array([328,327,329,20,19,21,0.]); b=a*p
    print('two rooms / duplicate ports / fixed exterior:',check(n,groups,edges,ports,Y,a,beta,p,b,np.array([1.,-1.,.1,-.1])))
    # Single sealed room connected only by duct; external port is fixed.
    n=4; a=np.full(n,.0003); p=np.array([328.,328.,328.,0.]); beta=np.array([0.,0.,0.,.2])
    print('one room / fixed exterior:',check(n,[[0,1,2]],[(0,1,1),(1,2,1)],[0,3],np.array([[.015,-.015],[-.015,.015]]),a,beta,p,a*p,np.zeros(2)))
    # Closed grille has zero derivative; compression keeps projected system invertible.
    print('closed grille:',check(n,[[0,1,2]],[(0,1,1),(1,2,1)],[0,3],np.zeros((2,2)),a,beta,p,a*p+np.array([.01,.01,.01,0]),np.zeros(2)))
    print('PASS: matrix and residual identities (synthetic only)')
