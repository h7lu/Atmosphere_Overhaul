struct Params {
    n: u32, e: u32, c: u32, m: u32,
    source: u32, destination: u32, mode: u32, force: u32,
    a: f32, top: f32, gas: f32, kappa: f32,
    tolSq: f32, finalTolSq: f32, pad0: f32, pad1: f32,
};
@group(0) @binding(0) var<storage, read> meshData: array<i32>;
@group(0) @binding(1) var<storage, read> geo: array<f32>;
@group(0) @binding(2) var<storage, read> donor: array<i32>;
@group(0) @binding(3) var<storage, read> dg: array<u32>;
@group(0) @binding(4) var<storage, read> inputData: array<f32>;
@group(0) @binding(5) var<storage, read_write> scratch: array<f32>;
@group(0) @binding(6) var<storage, read_write> outputData: array<f32>;
@group(0) @binding(7) var<uniform> P: Params;

fn CA(e: u32) -> u32 { return u32(meshData[e]); }
fn CB(e: u32) -> u32 { return u32(meshData[P.e + e]); }
fn Begin(c: u32) -> i32 { return meshData[2u * P.e + c]; }
fn EdgeAt(s: u32) -> u32 { return u32(meshData[2u * P.e + P.n + 1u + s]); }
fn SignAt(s: u32) -> f32 { return f32(meshData[4u * P.e + P.n + 1u + s]); }
fn DB(l: u32) -> f32 { return geo[2u * P.e + P.n + l]; }
fn BC(l: u32) -> f32 { return geo[2u * P.e + P.n + 8u + l]; }
fn Dist(e: u32) -> f32 { return geo[e]; }
fn Len(e: u32) -> f32 { return geo[P.e + e]; }
fn Area(c: u32) -> f32 { return geo[2u * P.e + c]; }
fn Depth(c: u32) -> f32 { return inputData[c] - P.top; }
fn Wind(l: u32, e: u32) -> f32 { return inputData[9u * P.n + l * P.e + e]; }
fn Theta(l: u32, c: u32) -> f32 { return inputData[P.n + l * P.n + c]; }
fn FluxIndex(kind: u32, l: u32, e: u32) -> u32 { return 41u * P.n + (kind * 8u + l) * P.e + e; }
fn Minmod(x: f32, y: f32, z: f32) -> f32 {
    if (x > 0.0 && y > 0.0 && z > 0.0) { return min(x, min(y, z)); }
    if (x < 0.0 && y < 0.0 && z < 0.0) { return max(x, max(y, z)); }
    return 0.0;
}
fn ReconstructTheta(l: u32, e: u32, positive: bool) -> f32 {
    var d = CB(e); var r = CA(e); var up = u32(donor[P.e + e]);
    if (positive) { d = CA(e); r = CB(e); up = u32(donor[e]); }
    let v = Theta(l, d); let back = v - Theta(l, up); let front = Theta(l, r) - v;
    return v + 0.5 * Minmod(2.0 * back, 0.5 * (back + front), 2.0 * front);
}
fn VerticalValue(wind: bool, l: u32, h: u32) -> f32 { if (wind) { return Wind(l, h); } return Theta(l, h); }
fn VerticalReconstruct(wind: bool, dn: u32, h: u32, positive: bool) -> f32 {
    let v = VerticalValue(wind, dn, h);
    var below: u32 = 0u; if (dn > 0u) { below = dn - 1u; }
    let back = v - VerticalValue(wind, below, h);
    let front = VerticalValue(wind, min(7u, dn + 1u), h) - v;
    var dirSign: f32 = -0.5; if (positive) { dirSign = 0.5; }
    return v + dirSign * Minmod(2.0 * back, 0.5 * (back + front), 2.0 * front);
}
fn VerticalFlux(k: u32, c: u32) -> f32 { if (k == 0u || k == 8u) { return 0.0; } return scratch[32u * P.n + k * P.n + c]; }
fn VTheta(k: u32, c: u32) -> f32 {
    let f = VerticalFlux(k, c);
    if (k == 0u || k == 8u) { return 0.0; }
    if (f >= 0.0) { return f * VerticalReconstruct(false, k - 1u, c, true); }
    return f * VerticalReconstruct(false, k, c, false);
}
fn EdgeVertical(k: u32, e: u32) -> f32 { return 0.5 * (VerticalFlux(k, CA(e)) + VerticalFlux(k, CB(e))); }
fn VWind(k: u32, e: u32, f: f32) -> f32 {
    if (k == 0u || k == 8u) { return 0.0; }
    if (f >= 0.0) { return f * VerticalReconstruct(true, k - 1u, e, true); }
    return f * VerticalReconstruct(true, k, e, false);
}
fn Divergence(kind: u32, l: u32, c: u32) -> f32 {
    var sum: f32 = 0.0;
    for (var s: i32 = Begin(c); s < Begin(c + 1u); s++) {
        let e = EdgeAt(u32(s));
        sum += (SignAt(u32(s)) * Len(e)) * scratch[FluxIndex(kind, l, e)];
    }
    return sum / max(1.0, Area(c));
}

fn NV() -> u32 { return 2u * P.n - 4u; }
fn Word(w: u32) -> u32 { return dg[w]; }
fn VCell(v: u32, k: u32) -> u32 { return Word(3u * v + k); }
fn VEdgeSigned(v: u32, k: u32) -> i32 { return bitcast<i32>(Word(3u * NV() + 3u * v + k)); }
fn VEdge(v: u32, k: u32) -> u32 { return u32(abs(VEdgeSigned(v, k)) - 1); }
fn VSign(v: u32, k: u32) -> f32 { if (VEdgeSigned(v, k) > 0) { return 1.0; } return -1.0; }
fn ELeft(e: u32) -> u32 { return Word(6u * NV() + e); }
fn ERight(e: u32) -> u32 { return Word(6u * NV() + P.e + e); }
fn Ccw(s: u32) -> u32 { return Word(6u * NV() + 2u * P.e + s); }
fn KiteFraction(v: u32, k: u32) -> f32 { return bitcast<f32>(Word(6u * NV() + 4u * P.e + 3u * v + k)); }
fn VInverseArea(v: u32) -> f32 { return bitcast<f32>(Word(9u * NV() + 4u * P.e + v)); }
fn VCoriolis(v: u32) -> f32 { return bitcast<f32>(Word(10u * NV() + 4u * P.e + v)); }
fn CentredRight(e: u32) -> f32 { return bitcast<f32>(Word(11u * NV() + 4u * P.e + e)); }
fn ClustWeight(e: u32, dir: u32, k: u32) -> f32 { return bitcast<f32>(Word(11u * NV() + 5u * P.e + 8u * e + 4u * dir + k)); }
fn CcwFraction(s: u32) -> f32 { return bitcast<f32>(Word(11u * NV() + 13u * P.e + s)); }
fn NuDiv() -> f32 { return bitcast<f32>(Word(11u * NV() + 15u * P.e)); }
fn NuRot() -> f32 { return bitcast<f32>(Word(11u * NV() + 15u * P.e + 1u)); }
fn InverseCp() -> f32 { return bitcast<f32>(Word(11u * NV() + 15u * P.e + 2u)); }
fn KineticVertexBlend() -> f32 { return bitcast<f32>(Word(11u * NV() + 15u * P.e + 3u)); }
fn CcwVertex(s: u32) -> u32 { return Word(11u * NV() + 15u * P.e + 4u + s); }
fn VertexKineticWeight(v: u32, k: u32) -> f32 { return bitcast<f32>(Word(11u * NV() + 17u * P.e + 4u + 3u * v + k)); }

fn SK(l: u32, c: u32) -> u32 { return l * P.n + c; }
fn SD(l: u32, c: u32) -> u32 { return 8u * P.n + l * P.n + c; }
fn SD2(l: u32, c: u32) -> u32 { return 16u * P.n + l * P.n + c; }
fn SQHat(l: u32, e: u32) -> u32 { return 41u * P.n + 16u * P.e + l * P.e + e; }
fn SG(l: u32, e: u32) -> u32 { return 41u * P.n + 24u * P.e + l * P.e + e; }
fn SC(l: u32, e: u32) -> u32 { return 41u * P.n + 32u * P.e + l * P.e + e; }
fn SVx(l: u32, v: u32) -> u32 { return 41u * P.n + 40u * P.e + l * NV() + v; }

fn Vorticity(l: u32, v: u32) -> f32 {
    var circulation: f32 = 0.0;
    for (var k: u32 = 0u; k < 3u; k++) { let e = VEdge(v, k); circulation += (VSign(v, k) * Dist(e)) * Wind(l, e); }
    return circulation * VInverseArea(v);
}
fn TriskSum(l: u32, e: u32, massFlux: bool, qe: f32) -> f32 {
    var sum: f32 = 0.0; let de = Dist(e);
    for (var side: u32 = 0u; side < 2u; side++) {
        var i = CB(e); var ne: f32 = -1.0;
        if (side == 0u) { i = CA(e); ne = 1.0; }
        let b = Begin(i); let count = Begin(i + 1u) - b;
        var j: i32 = 0;
        for (var k: i32 = 0; k < count; k++) { if (Ccw(u32(b + k)) == e) { j = k; } }
        var acc: f32 = 0.0;
        for (var k2: i32 = 1; k2 < count; k2++) {
            acc += CcwFraction(u32(b + (j + k2 - 1) % count));
            let e2 = Ccw(u32(b + (j + k2) % count));
            var ne2: f32 = -1.0; if (CA(e2) == i) { ne2 = 1.0; }
            let w = ne * ne2 * (0.5 - acc) * Len(e2) / de;
            var value: f32;
            if (massFlux) { value = scratch[FluxIndex(0u, l, e2)] * (0.5 * (qe + scratch[SQHat(l, e2)])); }
            else { value = Wind(l, e2); }
            sum += w * value;
        }
    }
    return sum;
}
fn Hyper(l: u32, e: u32) -> f32 {
    return -NuDiv() * (scratch[SD2(l, CB(e))] - scratch[SD2(l, CA(e))]) / Dist(e)
        - NuRot() * (scratch[SVx(l, ELeft(e))] - scratch[SVx(l, ERight(e))]) / Len(e);
}

@compute @workgroup_size(128)
fn CellVelocity(@builtin(global_invocation_id) gid: vec3<u32>) {
    let i = gid.x; if (i >= 8u * P.n) { return; }
    let l = i / P.n; let c = i % P.n;
    var ke: f32 = 0.0; var div: f32 = 0.0;
    for (var s: i32 = Begin(c); s < Begin(c + 1u); s++) {
        let e = EdgeAt(u32(s)); let u = Wind(l, e);
        ke += (0.25 * Len(e) * Dist(e)) * u * u;
        div += (SignAt(u32(s)) * Len(e)) * u;
    }
    let area = Area(c);
    scratch[SK(l, c)] = ke / area; scratch[SD(l, c)] = div / area;
    for (var hh: u32 = 0u; hh < 2u; hh++) {
        let g = i + hh * 8u * P.n; if (g >= 8u * NV()) { continue; }
        let lv = g / NV(); let v = g % NV();
        var h: f32 = 0.0;
        for (var k: u32 = 0u; k < 3u; k++) { h += KiteFraction(v, k) * (DB(lv) * Depth(VCell(v, k))); }
        scratch[SVx(lv, v)] = (Vorticity(lv, v) + VCoriolis(v)) / max(1.0, h);
    }
}

@compute @workgroup_size(128)
fn EdgeFlux(@builtin(global_invocation_id) gid: vec3<u32>) {
    let i = gid.x; if (i >= 8u * P.e) { return; }
    let l = i / P.e; let e = i % P.e; let a = CA(e); let b = CB(e);
    let u = Wind(l, e); let depth = 0.5 * (Depth(a) + Depth(b));
    let f = u * DB(l) * depth;
    scratch[FluxIndex(0u, l, e)] = f;
    scratch[FluxIndex(1u, l, e)] = f * ReconstructTheta(l, e, u >= 0.0);
    let ia = l * P.n + a; let ib = l * P.n + b;
    let aa = P.gas * inputData[17u * P.n + 8u * P.e + ia] / inputData[9u * P.n + 8u * P.e + ia];
    let ab = P.gas * inputData[17u * P.n + 8u * P.e + ib] / inputData[9u * P.n + 8u * P.e + ib];
    let d = max(1.0, Dist(e));
    let grad = (Depth(b) - Depth(a)) / d;
    let phi = (inputData[25u * P.n + 8u * P.e + ib] - inputData[25u * P.n + 8u * P.e + ia]) / d;
    outputData[9u * P.n + i] = -phi - 0.5 * (aa + ab) * BC(l) * grad;
    let ut = TriskSum(l, e, false, 0.0);
    let left = ELeft(e); let right = ERight(e);
    let centred = CentredRight(e) * scratch[SVx(l, right)] + (1.0 - CentredRight(e)) * scratch[SVx(l, left)];
    var dir: u32 = 1u; var up = left;
    if (ut >= 0.0) { dir = 0u; up = right; }
    var lust = ClustWeight(e, dir, 0u) * scratch[SVx(l, up)];
    for (var k: u32 = 0u; k < 3u; k++) {
        let side = VEdge(up, k);
        var across = ELeft(side); if (ELeft(side) == up) { across = ERight(side); }
        lust += ClustWeight(e, dir, k + 1u) * scratch[SVx(l, across)];
    }
    let beta = abs(ut) / sqrt(u * u + ut * ut + 1e-20);
    scratch[SQHat(l, e)] = beta * lust + (1.0 - beta) * centred;
    scratch[SG(l, e)] = (scratch[SD(l, b)] - scratch[SD(l, a)]) / Dist(e);
    scratch[SC(l, e)] = (Vorticity(l, left) - Vorticity(l, right)) / Len(e);
}

@compute @workgroup_size(128)
fn MassColumns(@builtin(global_invocation_id) gid: vec3<u32>) {
    let c = gid.x; if (c >= P.n) { return; }
    var total: f32 = 0.0;
    for (var l: u32 = 0u; l < 8u; l++) {
        let div = Divergence(0u, l, c); scratch[24u * P.n + l * P.n + c] = div;
        outputData[18u * P.n + 8u * P.e + l * P.n + c] = div; total += div;
    }
    outputData[c] = -total;
    var f: f32 = 0.0; scratch[32u * P.n + c] = 0.0; outputData[9u * P.n + 8u * P.e + c] = 0.0;
    for (var l: u32 = 0u; l < 8u; l++) {
        f -= DB(l) * (-total) + scratch[24u * P.n + l * P.n + c];
        scratch[32u * P.n + (l + 1u) * P.n + c] = f; outputData[9u * P.n + 8u * P.e + (l + 1u) * P.n + c] = f;
    }
    for (var l2: u32 = 0u; l2 < 8u; l2++) {
        var div: f32 = 0.0;
        for (var s: i32 = Begin(c); s < Begin(c + 1u); s++) {
            let e = EdgeAt(u32(s));
            div += (SignAt(u32(s)) * Len(e)) * scratch[SG(l2, e)];
        }
        scratch[SD2(l2, c)] = div / Area(c);
    }
    let blend = KineticVertexBlend();
    if (blend > 0.0) {
        for (var l4: u32 = 0u; l4 < 8u; l4++) {
            var remap: f32 = 0.0;
            for (var s: i32 = Begin(c); s < Begin(c + 1u); s++) {
                let v = CcwVertex(u32(s)); var kv: f32 = 0.0;
                for (var k: u32 = 0u; k < 3u; k++) { let u = Wind(l4, VEdge(v, k)); kv += VertexKineticWeight(v, k) * u * u; }
                remap += CcwFraction(u32(s)) * kv;
            }
            scratch[SK(l4, c)] = (1.0 - blend) * scratch[SK(l4, c)] + blend * remap;
        }
    }
    for (var hh: u32 = 0u; hh < 2u; hh++) {
        let v = c + hh * P.n; if (v >= NV()) { continue; }
        for (var l3: u32 = 0u; l3 < 8u; l3++) {
            var circulation: f32 = 0.0;
            for (var k: u32 = 0u; k < 3u; k++) { let e = VEdge(v, k); circulation += (VSign(v, k) * Dist(e)) * scratch[SC(l3, e)]; }
            scratch[SVx(l3, v)] = circulation * VInverseArea(v);
        }
    }
}

@compute @workgroup_size(128)
fn CellTendencies(@builtin(global_invocation_id) gid: vec3<u32>) {
    let i = gid.x; if (i >= 8u * P.n) { return; }
    let l = i / P.n; let c = i % P.n;
    var power: f32 = 0.0;
    for (var s: i32 = Begin(c); s < Begin(c + 1u); s++) {
        let e = EdgeAt(u32(s));
        power += -Len(e) * Dist(e) * scratch[FluxIndex(0u, l, e)] * Hyper(l, e);
    }
    let exner = inputData[17u * P.n + 8u * P.e + i] / Theta(l, c);
    outputData[P.n + i] = -Divergence(1u, l, c) - (VTheta(l + 1u, c) - VTheta(l, c))
        + (0.5 * power / Area(c)) * InverseCp() / exner;
}

@compute @workgroup_size(128)
fn WindFinish(@builtin(global_invocation_id) gid: vec3<u32>) {
    let i = gid.x; if (i >= 8u * P.e) { return; }
    let l = i / P.e; let e = i % P.e; let a = CA(e); let b = CB(e);
    let d = Dist(e);
    var value = outputData[9u * P.n + i] + TriskSum(l, e, true, scratch[SQHat(l, e)])
        - (scratch[SK(l, b)] - scratch[SK(l, a)]) / d + Hyper(l, e);
    let upper = EdgeVertical(l, e); let lower = EdgeVertical(l + 1u, e);
    value += (-VWind(l + 1u, e, lower) + VWind(l, e, upper) + Wind(l, e) * (lower - upper))
        / max(1.0, DB(l) * 0.5 * (Depth(a) + Depth(b)));
    outputData[9u * P.n + i] = value;
}
