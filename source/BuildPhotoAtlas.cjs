'use strict';

const fs = require('node:fs');
const path = require('node:path');
const crypto = require('node:crypto');
const assert = require('node:assert/strict');
const catalog = JSON.parse(fs.readFileSync(path.join(__dirname, 'MapPhotoMapping.json'), 'utf8'));
const photoAssets = path.join(__dirname, 'photo-assets');

// Screen contours traced on the 1024 x 576 Willow Creek reference, in native pixels.
const willowBuilding = {
  'Cypress Terrace': [[141,170],[158,164],[180,165],[199,174],[205,182],[205,208],[194,215],[155,214],[144,207]],
  'Oakenstead': [[246,233],[269,216],[281,213],[294,206],[313,212],[313,219],[328,225],[329,257],[313,265],[286,271],[254,268],[247,260]],
  'Umbrage Manor': [[387,177],[400,169],[415,169],[421,173],[440,169],[454,174],[454,201],[443,213],[413,216],[391,208]],
  'Ophelia Villa': [[558,198],[568,191],[571,178],[585,167],[602,181],[617,185],[625,196],[624,226],[605,238],[577,236],[558,226]],
  'Parkshore': [[461,225],[478,215],[492,205],[507,210],[516,220],[532,222],[538,230],[538,253],[529,265],[491,270],[465,259]],
  'Brook Bungalow': [[736,210],[747,204],[766,204],[787,208],[790,215],[784,221],[784,242],[769,251],[745,246],[736,236]],
  'Riverside Roost': [[679,272],[699,258],[712,260],[724,253],[735,259],[728,273],[726,292],[709,302],[684,296],[678,287]],
  'Pique Hearth': [[749,269],[758,257],[772,250],[789,258],[807,261],[809,294],[792,306],[763,308],[751,300]],
  'Rindle Rose': [[810,294],[825,286],[847,289],[862,296],[857,315],[817,314],[809,305]],
  'Municipal Muses': [[175,367],[185,351],[200,346],[239,354],[255,372],[252,406],[238,414],[191,414],[178,402]],
  'The Blue Velvet': [[257,401],[272,383],[276,374],[297,370],[322,373],[337,384],[336,408],[324,425],[321,437],[281,445],[255,435]],
  'Movers & Shakers': [[339,405],[348,396],[359,391],[372,398],[395,403],[401,412],[399,437],[391,448],[373,454],[329,444],[330,424]],
  'Willow Creek Archive': [[384,470],[389,459],[402,442],[403,427],[413,421],[429,414],[448,417],[467,427],[485,432],[485,466],[462,485],[437,498],[402,499],[385,489]],
  'Crick Cabana': [[556,351],[570,340],[587,345],[611,356],[619,366],[614,377],[602,383],[568,370],[556,365]],
  'Daisy Hovel': [[678,368],[700,352],[722,346],[740,357],[736,377],[714,392],[686,389],[678,382]],
  'Streamlet Single': [[595,413],[608,398],[620,384],[635,388],[656,398],[660,409],[647,425],[625,434],[598,427]],
  'Garden Essence': [[786,407],[797,398],[787,391],[803,378],[822,380],[849,369],[870,382],[868,396],[855,413],[826,431],[798,435],[788,427]]
};
const willowOpen = {
  'Hallow Slough': [[495,181],[538,172],[561,187],[532,204]],
  'Potters Splay': [[821,266],[854,234],[915,241],[894,274]],
  'Bargain Bend': [[681,461],[730,431],[823,465],[776,499]],
  'Magnolia Blossom': [[278,329],[390,287],[510,323],[395,375]]
};

function assetSha(frameId) {
  const asset = ['.png', '.jpeg', '.jpg', '.webp'].map(ext => path.join(photoAssets, frameId + ext))
    .find(file => fs.existsSync(file));
  return asset ? crypto.createHash('sha256').update(fs.readFileSync(asset)).digest('hex') : null;
}

function photoOutline(points, frame) {
  return points.map(([x, y]) => [x / frame.width, y / frame.height]);
}

function imagePoint([u, v], frame) {
  return [u * frame.width, v * frame.height];
}

function validPoint(point) {
  return Array.isArray(point) && point.length === 2 && point.every(value => Number.isFinite(value) && value >= 0 && value <= 1);
}

function clipOutline(polygon, signedDistance) {
  const clipped = [];
  for (let i = 0; i < polygon.length; i++) {
    const a = polygon[i];
    const b = polygon[(i + 1) % polygon.length];
    const da = signedDistance(a);
    const db = signedDistance(b);
    if (da <= 0) clipped.push(a);
    if ((da < 0 && db > 0) || (da > 0 && db < 0)) {
      const t = da / (da - db);
      clipped.push([a[0] + t * (b[0] - a[0]), a[1] + t * (b[1] - a[1])]);
    }
  }
  return clipped;
}

function cross(a, b, p) {
  return (b[0] - a[0]) * (p[1] - a[1]) - (b[1] - a[1]) * (p[0] - a[0]);
}

function convexOutlineAround(points, center) {
  if (!Array.isArray(points) || points.length < 3 || !points.every(validPoint)) return null;
  const turns = points.map((a, index) => cross(a, points[(index + 1) % points.length], points[(index + 2) % points.length]));
  const direction = Math.sign(turns.find(turn => Math.abs(turn) > 1e-8) || 0);
  if (!direction || !turns.every(turn => turn * direction >= -1e-8)) return null;
  const containsCenter = points.every((point, index) => cross(point, points[(index + 1) % points.length], center) * direction >= -1e-8);
  return containsCenter ? points : null;
}

function approximateSelectionPolygon(center, neighbors, frame, tracedOutline) {
  const [cx, cy] = imagePoint(center, frame);
  const horizontalRadius = frame.height * 0.10;
  const verticalRadius = frame.height * 0.075;
  // A bounded control region around a known photo marker. It carries no terrain or building geometry.
  const localRegion = Array.from({ length: 24 }, (_, index) => {
    const angle = 2 * Math.PI * index / 24;
    return [cx + horizontalRadius * Math.cos(angle), cy + verticalRadius * Math.sin(angle)];
  });
  const traced = convexOutlineAround(tracedOutline, center);
  let region = traced ? traced.map(point => imagePoint(point, frame)) : localRegion;
  const limits = ([x, y]) => [cx - horizontalRadius - x, x - cx - horizontalRadius,
    cy - verticalRadius - y, y - cy - verticalRadius, -x, x - frame.width, -y, y - frame.height];
  for (let i = 0; i < 8; i++) region = clipOutline(region, point => limits(point)[i]);

  for (const [nx, ny] of neighbors) {
    const dx = nx - cx;
    const dy = ny - cy;
    const distance = Math.hypot(dx, dy);
    if (distance < 0.001) continue;
    const threshold = distance / 2 - Math.min(frame.height * 0.0025, distance * 0.09);
    region = clipOutline(region, ([x, y]) => ((x - cx) * dx + (y - cy) * dy) / distance - threshold);
  }

  assert.ok(region.length >= 3 && region.length <= 64, `Degenerate photo selection region: ${frame.id} / ${center}`);
  const outline = photoOutline(region, frame).map(point => point.map(value => Math.max(0, Math.min(1, value))));
  assert.ok(convexOutlineAround(outline, center), `Photo region lost its anchor: ${frame.id} / ${center}`);
  return outline;
}

function setPhotoSelectionRegions(frame, registrations) {
  const editable = registrations.filter(item => validPoint(item.centerTopLeft));
  const groups = new Map();
  for (const item of editable) {
    const key = item.centerTopLeft.join(',');
    if (!groups.has(key)) groups.set(key, []);
    groups.get(key).push(item);
  }
  const neighbors = [...groups.values()].map(group => imagePoint(group[0].centerTopLeft, frame));
  for (const group of groups.values()) {
    const approximate = group.filter(item => item.groundOutlineStatus !== 'verified_for_exact_photo' &&
      item.buildingGlowStatus !== 'verified_for_exact_photo');
    if (!approximate.length) continue;
    const singleOutline = group.length === 1 ? group[0].approximateGroundOutlineTopLeft : null;
    const selection = approximateSelectionPolygon(group[0].centerTopLeft, neighbors, frame, singleOutline);
    for (const item of approximate) item.approximateSelectionOutlineTopLeft = selection;
  }
}

const willow = catalog.frames.find(item => item.id === 'willow-simscommunity-2015');
const willowHash = assetSha(willow.id);
assert.equal(willowHash, '2362a373e1b967cc27c2d6f98900ec5327101666f3d62d531209688a82d7d2ae');
willow.sha256 = willowHash;
for (const lot of catalog.worlds.find(world => world.name === '윌로우 크릭').lots) {
  const building = willowBuilding[lot.photoLabel];
  const open = willowOpen[lot.photoLabel];
  assert.ok(building || open, lot.photoLabel);
  const geometry = lot.imageRegistration;
  geometry.buildingGlowOutline = photoOutline(building || open, willow);
  geometry.buildingGlowStatus = 'verified_for_exact_photo';
  // The silhouette itself accepts a click. For open terrain use the visible plot edge.
  if (open) {
    geometry.approximateGroundOutlineTopLeft = photoOutline(open, willow);
    geometry.groundOutlineStatus = 'verified_for_exact_photo';
  }
}

const newcrest = catalog.frames.find(item => item.id === 'newcrest-thetab-2023');
const newcrestHash = assetSha(newcrest.id);
if (newcrestHash) {
  newcrest.sha256 = newcrestHash;
  for (const lot of catalog.worlds.find(world => world.name === '뉴크레스트').lots) {
    const geometry = lot.imageRegistration;
    geometry.groundOutlineStatus = 'verified_for_exact_photo';
    geometry.buildingGlowOutline = geometry.approximateGroundOutlineTopLeft;
    geometry.buildingGlowStatus = 'verified_for_exact_photo';
  }
}

for (const frame of catalog.frames) {
  const hash = assetSha(frame.id);
  if (hash) frame.sha256 = hash;
  const registrations = catalog.worlds.flatMap(world => world.lots.map(lot => lot.imageRegistration))
    .filter(registration => registration && registration.frameId === frame.id);
  setPhotoSelectionRegions(frame, registrations);
}
for (const wiki of catalog.interactiveReferences) {
  const name = wiki.source.map.split('/Map:').pop().toLowerCase().replace(/[^a-z0-9]+/g, '-');
  const hash = assetSha('wiki-map-' + name);
  if (hash) wiki.source.sha256 = hash;
  if (!hash && !wiki.source.backgroundUrl) continue;
  const [width, coordinateHeight] = wiki.mapBounds[1];
  const height = name === 'willow-creek' ? 1001 : coordinateHeight;
  setPhotoSelectionRegions({ id: 'wiki-map-' + name, width, height }, wiki.verifiedLotLinks);
}

const groups = new Set(catalog.frames.map(frame => frame.worldName));
for (const name of ['빈든부르크', '헨포드-온-베이글리']) groups.add(name);
assert.equal(groups.size, 16);
fs.writeFileSync(path.join(__dirname, 'MapPhotoCatalog.json'), JSON.stringify(catalog, null, 2) + '\n');
