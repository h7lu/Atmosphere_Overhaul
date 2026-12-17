struct SurfaceParams { n: u32, refresh: u32, longwaveMode: u32, solarScale: f32, seconds: f32, dayProgress: f32, yearProgress: f32, opticalScale: f32 };
@group(0) @binding(0) var<storage, read> surfaceStatic: array<f32>;
@group(0) @binding(1) var<storage, read> surfaceInput: array<f32>;
@group(0) @binding(2) var<storage, read_write> surfaceOutput: array<f32>;
@group(0) @binding(3) var<uniform> sp: SurfaceParams;
@group(0) @binding(4) var<storage, read> surfaceClouds: array<f32>;
@group(0) @binding(5) var<storage, read_write> surfaceOptics: array<f32>;

const PI: f32 = 3.14159265358979323846;
const SIGMA: f32 = 5.670374419e-8;

struct Ground { skin: f32, slab: f32, exchange: f32 };

fn advanceGround(skin: f32, slab: f32, skinCapacity: f32, slabCapacity: f32, albedo: f32, emissivity: f32, unstableK: f32, stableK: f32,
        restoreTo: f32, restoringRate: f32, solar: f32, downLongwave: f32, airAtSurface: f32, externalHeat: f32, seconds: f32,
        conductance: f32, slabFloor: f32) -> Ground {
    let difference = skin - airAtSurface;
    let exchange = clamp(select(stableK, unstableK, difference > 0.0) * difference, -100.0, 400.0);
    let outgoing = emissivity * SIGMA * pow(max(180.0, skin), 4.0);
    var nextSkin = skin + (solar * (1.0 - albedo) + downLongwave - outgoing - exchange + externalHeat
        + (restoreTo - skin) * skinCapacity * restoringRate) * seconds / skinCapacity;
    var nextSlab = nextSkin;
    if (slabCapacity > 1.0) {
        let restored = slab + (max(restoreTo, slabFloor) - slab) * restoringRate * seconds;
        let mean = (skinCapacity * nextSkin + slabCapacity * restored) / (skinCapacity + slabCapacity);
        let split = (nextSkin - restored) * exp(-conductance * (1.0 / skinCapacity + 1.0 / slabCapacity) * seconds);
        nextSkin = mean + slabCapacity / (skinCapacity + slabCapacity) * split;
        nextSlab = mean - skinCapacity / (skinCapacity + slabCapacity) * split;
    }
    return Ground(clamp(nextSkin, 180.0, 340.0), clamp(nextSlab, 180.0, 340.0), exchange);
}

fn cloudOptics(id: u32, n: u32) -> vec2<f32> {
    var clear = 1.0;
    var through = 1.0;
    var lowMax = 0.0;
    for (var l = 0u; l < 8u; l = l + 1u) {
        let mm = surfaceClouds[l * n + id];
        if (mm <= 0.0) { continue; }
        let f = 1.0 - exp(-mm / 0.1);
        if (f < 1e-6) { continue; }
        if (l >= 4u) { lowMax = max(lowMax, f); }
        let perMm = select(150.0, 50.0, surfaceClouds[(8u + l) * n + id] < 253.15);
        let tau = sp.opticalScale * perMm * mm / f;
        through = through * (1.0 - f + f / (1.0 + 0.1125 * tau));
        clear = clear * (1.0 - f);
    }

    return vec2<f32>(select(1.0 - clear, lowMax, sp.longwaveMode == 1u), through);
}

@compute @workgroup_size(128)
fn SurfaceStep(@builtin(global_invocation_id) gid: vec3<u32>) {
    let id = gid.x;
    let n = sp.n;
    if (id >= n) { return; }
    let land = clamp(surfaceStatic[id], 0.0, 1.0);
    let landAlbedo = surfaceStatic[n + id];
    let landSkinCapacity = max(1.0, surfaceStatic[2u * n + id]);
    let landSlabCapacity = surfaceStatic[3u * n + id];
    let landTarget = surfaceStatic[4u * n + id];
    let landRate = surfaceStatic[5u * n + id];
    let waterAlbedo = surfaceStatic[6u * n + id];
    let waterCapacity = max(1.0, surfaceStatic[7u * n + id]);
    let seaTarget = surfaceStatic[9u * n + id];
    let seaRate = surfaceStatic[10u * n + id];
    let seaIce = clamp(surfaceStatic[11u * n + id], 0.0, 1.0);
    let longitude = surfaceStatic[12u * n + id];
    let latitudeY = clamp(surfaceStatic[13u * n + id], -1.0, 1.0);
    let landConductance = surfaceStatic[14u * n + id];
    let iceConductance = surfaceStatic[15u * n + id];
    let iceAlbedo = surfaceStatic[16u * n + id];
    let iceSkinCapacity = max(1.0, surfaceStatic[17u * n + id]);
    let leadMixingRate = surfaceStatic[18u * n + id];

    let air = surfaceInput[4u * n + id];
    let airAtSurface = air + surfaceInput[5u * n + id];
    if (sp.refresh != 0u) {
        let optics = cloudOptics(id, n);
        surfaceOptics[id] = optics.x;
        surfaceOptics[n + id] = optics.y;
    }
    let cloudCover = clamp(surfaceOptics[id], 0.0, 1.0);

    let transmission = clamp(surfaceOptics[n + id] * surfaceInput[6u * n + id], 0.0, 1.0);
    let airCapacity = max(1.0, surfaceInput[7u * n + id]);
    let externalHeat = surfaceInput[8u * n + id];

    let cosLatitude = sqrt(max(0.0, 1.0 - latitudeY * latitudeY));
    let declination = (23.5 * PI / 180.0) * sin(2.0 * PI * sp.yearProgress);
    let cosHourAngle = cos(2.0 * PI * sp.dayProgress + longitude - PI);
    let sinElevation = clamp(latitudeY * sin(declination) + cosLatitude * cos(declination) * cosHourAngle, 0.0, 1.0);

    let solar = 1361.0 * sp.solarScale * sinElevation * transmission;

    let downLongwave = select(0.78 * SIGMA * pow(max(180.0, air), 4.0) * (0.82 + 0.18 * cloudCover), surfaceInput[10u * n + id], sp.longwaveMode == 2u);

    let l = advanceGround(surfaceInput[id], surfaceInput[n + id], landSkinCapacity, landSlabCapacity, landAlbedo, 0.94, 15.0, 3.0,
        landTarget, landRate, solar, downLongwave, airAtSurface, externalHeat, sp.seconds, landConductance, 0.0);

    let w = advanceGround(surfaceInput[2u * n + id], 0.0, waterCapacity, 0.0, waterAlbedo, 0.94, 9.0, 3.0,
        seaTarget, seaRate, solar, downLongwave, airAtSurface, externalHeat, sp.seconds, 0.0, 0.0);

    let i = advanceGround(surfaceInput[9u * n + id], surfaceInput[3u * n + id], iceSkinCapacity, waterCapacity, iceAlbedo, 0.98,
        15.0, 3.0, min(seaTarget, 271.35), seaRate, solar, downLongwave, airAtSurface, externalHeat, sp.seconds, iceConductance, 271.35);
    var lead = w.skin;
    var under = i.slab;
    if (seaIce <= 1e-6) { under = lead; }
    else if (seaIce >= 1.0 - 1e-6) { lead = under; }
    else {

        let mean = (1.0 - seaIce) * lead + seaIce * under;
        let split = (lead - under) * exp(-leadMixingRate * sp.seconds);
        lead = mean + seaIce * split;
        under = mean - (1.0 - seaIce) * split;
    }
    let seaExchange = (1.0 - seaIce) * w.exchange + seaIce * i.exchange;
    surfaceOutput[id] = l.skin;
    surfaceOutput[n + id] = l.slab;
    surfaceOutput[2u * n + id] = lead;
    surfaceOutput[3u * n + id] = under;
    surfaceOutput[4u * n + id] = (land * l.exchange + (1.0 - land) * seaExchange) * sp.seconds / airCapacity;
    surfaceOutput[5u * n + id] = select(i.skin, min(lead, 273.15), seaIce <= 1e-6);
}
