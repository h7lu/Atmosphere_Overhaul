struct Params {
    n: u32, e: u32, c: u32, m: u32,
    source: u32, destination: u32, mode: u32, force: u32,
    a: f32, top: f32, gas: f32, kappa: f32,
    tolSq: f32, finalTolSq: f32, pad0: f32, pad1: f32,
};
@group(0) @binding(0) var<storage, read> meshData: array<i32>;
@group(0) @binding(1) var<storage, read> geo: array<f32>;
@group(0) @binding(2) var<storage, read> frozen: array<f32>;
@group(0) @binding(3) var<storage, read_write> work: array<f32>;
@group(0) @binding(4) var<storage, read_write> scalar: array<f32>;
@group(0) @binding(5) var<storage, read_write> partialSums: array<f32>;
@group(0) @binding(6) var<uniform> P: Params;

const SX: u32 = 0u; const SR: u32 = 1u; const SSHADOW: u32 = 2u; const SP: u32 = 3u; const SV: u32 = 4u;
const SS: u32 = 5u; const ST: u32 = 6u; const SPH: u32 = 7u; const SSH: u32 = 8u;
const SRHS: u32 = 9u; const SBQ: u32 = 10u; const SBU: u32 = 11u; const SDU: u32 = 12u; const SWW: u32 = 13u;
const STW: u32 = 14u; const SPHI: u32 = 15u; const SAD: u32 = 16u; const SHD: u32 = 17u; const SQD: u32 = 18u;
const TINY: f32 = 1.0e-30;

fn isActive() -> bool { return P.force != 0u || scalar[0] == 0.0; }
fn Q(slot: u32, i: u32) -> f32 { return work[slot * P.m + i]; }
fn F(field: u32, i: u32) -> f32 { return frozen[P.n + field * 8u * P.n + i]; }
fn Ps(c: u32) -> f32 { return frozen[c]; }
fn Db(l: u32) -> f32 { return geo[2u * P.e + P.n + l]; }
fn Bc(l: u32) -> f32 { return geo[2u * P.e + P.n + 8u + l]; }
fn CellA(e: u32) -> u32 { return u32(meshData[e]); }
fn CellB(e: u32) -> u32 { return u32(meshData[P.e + e]); }
fn Offset(c: u32) -> i32 { return meshData[2u * P.e + c]; }
fn EdgeAt(s: u32) -> u32 { return u32(meshData[2u * P.e + P.n + 1u + s]); }
fn SignAt(s: u32) -> f32 { return f32(meshData[4u * P.e + P.n + 1u + s]); }
fn isFinite(x: f32) -> bool { return x == x && abs(x) < 1.0e30; }

@compute @workgroup_size(128)
fn PressureColumn(@builtin(global_invocation_id) gid: vec3<u32>) {
    let c = gid.x; if (c >= P.n || !isActive()) { return; }
    var lower: f32 = 0.0;
    let depth = Ps(c) - P.top;
    let dp = Q(P.source, c);
    for (var li: i32 = 7; li >= 0; li--) {
        let l = u32(li); let i = l * P.n + c;
        let td = F(1u, i) * (300.0 * Q(P.source, P.n + i) - Db(l) * F(0u, i) * dp) / (Db(l) * depth)
            + F(2u, i) * P.kappa * Bc(l) * dp / F(3u, i);
        work[SPHI * P.m + i] = lower + P.gas * (td * F(4u, i) + F(2u, i) * F(6u, i) * dp);
        lower = lower + P.gas * (td * F(5u, i) + F(2u, i) * F(7u, i) * dp);
        work[SAD * P.m + i] = P.gas * td / F(3u, i) - F(8u, i) * Bc(l) * dp / F(3u, i);
    }
}

@compute @workgroup_size(128)
fn PressureEdge(@builtin(global_invocation_id) gid: vec3<u32>) {
    let i = gid.x; if (i >= 8u * P.e || !isActive()) { return; }
    let l = i / P.e; let e = i % P.e; let ca = CellA(e); let cb = CellB(e);
    let ia = l * P.n + ca; let ib = l * P.n + cb;
    let d = geo[e];
    let gradient = (Ps(cb) - Ps(ca)) / d;
    work[SWW * P.m + i] = -(Q(SPHI, ib) - Q(SPHI, ia)) / d - 0.5 * Bc(l) *
        ((Q(SAD, ia) + Q(SAD, ib)) * gradient + (F(8u, ia) + F(8u, ib)) * (Q(P.source, cb) - Q(P.source, ca)) / d);
}

@compute @workgroup_size(128)
fn Transport(@builtin(global_invocation_id) gid: vec3<u32>) {
    let c = gid.x; if (c >= P.n || !isActive()) { return; }
    let area = geo[2u * P.e + c];
    var total: f32 = 0.0;
    for (var l: u32 = 0u; l < 8u; l++) {
        var mf: f32 = 0.0; var tf: f32 = 0.0;
        for (var slot: i32 = Offset(c); slot < Offset(c + 1u); slot++) {
            let s = u32(slot); let edge = EdgeAt(s); let ca = CellA(edge); let cb = CellB(edge);
            let flux = SignAt(s) * geo[P.e + edge] * Q(P.source, l * P.e + edge) * Db(l) * (0.5 * (Ps(ca) + Ps(cb)) - P.top);
            mf += flux; tf += flux * 0.5 * (F(0u, l * P.n + ca) + F(0u, l * P.n + cb));
        }
        work[SHD * P.m + l * P.n + c] = mf / area;
        work[SQD * P.m + l * P.n + c] = tf / area;
        total += mf / area;
    }
    work[STW * P.m + c] = -total;
    var upper: f32 = 0.0;
    for (var l: u32 = 0u; l < 8u; l++) {
        let lowerFlux = upper + Db(l) * total - Q(SHD, l * P.n + c);
        var tu: f32 = 0.0; var tl: f32 = 0.0;
        if (l != 0u) { tu = 0.5 * (F(0u, (l - 1u) * P.n + c) + F(0u, l * P.n + c)); }
        if (l != 7u) { tl = 0.5 * (F(0u, (l + 1u) * P.n + c) + F(0u, l * P.n + c)); }
        work[STW * P.m + P.n + l * P.n + c] = (-Q(SQD, l * P.n + c) - lowerFlux * tl + upper * tu) / 300.0;
        upper = lowerFlux;
    }
}

@compute @workgroup_size(256)
fn VectorOp(@builtin(global_invocation_id) gid: vec3<u32>) {
    let i = gid.x;
    if (P.mode == 7u) { if (i < 8u * P.e) { work[SDU * P.m + i] = Q(SBU, i) + P.a * Q(SWW, i); } return; }
    if (i >= P.c) { return; }
    if (P.mode == 0u) {
        let b = Q(SBQ, i) + P.a * Q(STW, i);
        work[SRHS * P.m + i] = b; work[SR * P.m + i] = b; work[SSHADOW * P.m + i] = b;
        work[SX * P.m + i] = 0.0; work[SP * P.m + i] = 0.0; work[SV * P.m + i] = 0.0; return;
    }
    if (P.mode == 3u && scalar[0] == 2.0) { work[SX * P.m + i] += scalar[5] * Q(SPH, i); return; }
    if (!isActive()) { return; }
    if (P.mode == 1u) { let p = Q(SR, i) + scalar[8] * (Q(SP, i) - scalar[6] * Q(SV, i)); work[SP * P.m + i] = p; work[SPH * P.m + i] = p; }
    if (P.mode == 2u) { work[SS * P.m + i] = Q(SR, i) - scalar[5] * Q(SV, i); }
    if (P.mode == 3u) { work[SSH * P.m + i] = Q(SS, i); }
    if (P.mode == 4u) { work[SX * P.m + i] += scalar[5] * Q(SPH, i) + scalar[6] * Q(SSH, i); work[SR * P.m + i] = Q(SS, i) - scalar[6] * Q(ST, i); }
    if (P.mode == 5u) { work[P.destination * P.m + i] = Q(P.source, i) - P.a * P.a * Q(STW, i); }
}

var<workgroup> sum0: array<f32, 256>;
var<workgroup> sum1: array<f32, 256>;

@compute @workgroup_size(256)
fn ReducePartial(@builtin(global_invocation_id) gid: vec3<u32>, @builtin(local_invocation_id) lid: vec3<u32>,
                 @builtin(workgroup_id) wid: vec3<u32>) {
    let i = gid.x; let t = lid.x;
    var u: f32 = 0.0; var v: f32 = 0.0;
    if (i < P.c && isActive()) {
        if (P.mode == 0u) { u = Q(SRHS, i) * Q(SRHS, i); }
        if (P.mode == 1u) { u = Q(SR, i) * Q(SR, i); v = Q(SSHADOW, i) * Q(SR, i); }
        if (P.mode == 2u) { u = Q(SSHADOW, i) * Q(SV, i); }
        if (P.mode == 3u) { u = Q(SS, i) * Q(SS, i); }
        if (P.mode == 4u) { u = Q(ST, i) * Q(ST, i); v = Q(ST, i) * Q(SS, i); }
        if (P.mode == 5u) { let r = Q(SRHS, i) - Q(SV, i); u = r * r; }
    }
    sum0[t] = u; sum1[t] = v;
    workgroupBarrier();
    for (var s: u32 = 128u; s > 0u; s = s >> 1u) {
        if (t < s) { sum0[t] += sum0[t + s]; sum1[t] += sum1[t + s]; }
        workgroupBarrier();
    }
    if (t == 0u) { partialSums[wid.x * 2u] = sum0[0]; partialSums[wid.x * 2u + 1u] = sum1[0]; }
}

@compute @workgroup_size(256)
fn ReduceFinal(@builtin(local_invocation_id) lid: vec3<u32>) {
    let t = lid.x;
    var u: f32 = 0.0; var v: f32 = 0.0;
    let groups = (P.c + 255u) / 256u;
    for (var j: u32 = t; j < groups; j += 256u) { u += partialSums[2u * j]; v += partialSums[2u * j + 1u]; }
    sum0[t] = u; sum1[t] = v;
    workgroupBarrier();
    for (var s: u32 = 128u; s > 0u; s = s >> 1u) {
        if (t < s) { sum0[t] += sum0[t + s]; sum1[t] += sum1[t + s]; }
        workgroupBarrier();
    }
    if (t != 0u || !isActive()) { return; }
    u = sum0[0]; v = sum1[0];
    if (!isFinite(u) || !isFinite(v)) { scalar[0] = -1.0; return; }
    if (P.mode == 0u) { scalar[2] = u; scalar[3] = P.tolSq * max(u, 1.0e-24); }
    if (P.mode == 1u) {
        if (u <= scalar[3]) { scalar[0] = 1.0; return; }
        if (abs(v) < TINY || abs(scalar[6]) < TINY) { scalar[0] = -2.0; return; }
        scalar[1] += 1.0; scalar[7] = v; scalar[8] = (v / scalar[4]) * (scalar[5] / scalar[6]);
    }
    if (P.mode == 2u) { if (abs(u) < TINY) { scalar[0] = -2.0; } else { scalar[5] = scalar[7] / u; } }
    if (P.mode == 3u && u <= scalar[3]) { scalar[0] = 2.0; }
    if (P.mode == 4u) { if (u < TINY) { scalar[0] = -2.0; } else { scalar[6] = v / u; scalar[4] = scalar[7]; } }
    if (P.mode == 5u) {
        scalar[9] = u / max(scalar[2], 1.0e-24);
        if (scalar[9] <= P.finalTolSq) { scalar[0] = 1.0; } else { scalar[0] = -3.0; }
    }
}

@compute @workgroup_size(1)
fn FinishEarly() { if (scalar[0] == 2.0) { scalar[0] = 1.0; } }
