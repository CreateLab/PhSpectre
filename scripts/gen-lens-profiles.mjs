// Usage: node scripts/gen-lens-profiles.mjs <lensfun data/db directory> [output]
// Lensfun data is CC BY-SA 3.0; the output is a derived database, see THIRD_PARTY_NOTICES.md.
import fs from "node:fs";
import path from "node:path";
import zlib from "node:zlib";

const dir = process.argv[2];
const out = process.argv[3] ?? "PhSpectre/Assets/lens-profiles.json.gz";
if (!dir) throw new Error("Pass the Lensfun data/db directory.");

const makers = new Set(["canon", "nikon", "nikon corporation", "sigma", "sony", "tamron", "fujifilm", "viltrox"]);
const round = (v, digits = 6) => Number(Number(v).toPrecision(digits));
const text = (block, tag) => [...block.matchAll(new RegExp(`<${tag}(?:\\s[^>]*)?>([^<]*)</${tag}>`, "g"))].map(m => m[1].trim()).filter(Boolean);
const attr = (tag, name) => (tag.match(new RegExp(`\\b${name}="([^"]*)"`)) ?? [])[1];

const lenses = [];
for (const file of fs.readdirSync(dir).filter(f => f.endsWith(".xml")).sort()) {
  const xml = fs.readFileSync(path.join(dir, file), "utf8").replace(/<!--[\s\S]*?-->/g, "");
  for (const [, block] of xml.matchAll(/<lens>([\s\S]*?)<\/lens>/g)) {
    const maker = text(block, "maker")[0] ?? "";
    if (!makers.has(maker.toLowerCase())) continue;
    const names = [...new Set(text(block, "model"))];
    const crop = Number(text(block, "cropfactor")[0]);
    if (!names.length || !(crop > 0.5 && crop < 10)) continue;
    const ratio = (text(block, "aspect-ratio")[0] ?? "3:2").split(":").map(Number);
    const aspect = ratio.length === 2 && ratio[0] > 0 && ratio[1] > 0 ? ratio[0] / ratio[1] : 1.5;

    const distortion = new Map();
    let model = null;
    for (const [tag] of block.matchAll(/<distortion\b[^>]*>/g)) {
      const m = attr(tag, "model");
      if (m !== "ptlens" && m !== "poly3" && m !== "poly5") continue;
      if (attr(tag, "real-focal")) continue;
      model ??= m;
      if (m !== model) continue;
      const terms = m === "ptlens" ? ["a", "b", "c"] : m === "poly3" ? ["k1"] : ["k1", "k2"];
      const values = terms.map(t => Number(attr(tag, t)));
      const focal = Number(attr(tag, "focal"));
      if (!(focal > 0) || values.some(v => !Number.isFinite(v))) continue;
      distortion.set(focal, values.map(v => round(v)));
    }

    const vignetting = new Map();
    for (const [tag] of block.matchAll(/<vignetting\b[^>]*>/g)) {
      if (attr(tag, "model") !== "pa") continue;
      const focal = Number(attr(tag, "focal")), aperture = Number(attr(tag, "aperture")), distance = Number(attr(tag, "distance"));
      const k = ["k1", "k2", "k3"].map(t => Number(attr(tag, t)));
      if (!(focal > 0) || !(aperture > 0) || k.some(v => !Number.isFinite(v))) continue;
      const key = `${focal}/${aperture}`;
      if (!vignetting.has(key) || vignetting.get(key).distance < distance) vignetting.set(key, { focal, aperture, distance, k });
    }

    if (!distortion.size && !vignetting.size) continue;
    lenses.push({
      n: names,
      b: maker,
      t: text(block, "mount"),
      c: round(crop, 4),
      a: round(aspect, 4),
      m: model ?? undefined,
      d: [...distortion].sort((x, y) => x[0] - y[0]).map(([f, v]) => [f, ...v]),
      v: [...vignetting.values()].sort((x, y) => x.focal - y.focal || x.aperture - y.aperture).map(e => [e.focal, e.aperture, ...e.k.map(v => round(v))]),
    });
  }
}

const json = JSON.stringify({ source: "Lensfun database, CC BY-SA 3.0", lenses });
fs.mkdirSync(path.dirname(out), { recursive: true });
fs.writeFileSync(out, zlib.gzipSync(json, { level: 9 }));
const withD = lenses.filter(l => l.d.length).length, withV = lenses.filter(l => l.v.length).length;
console.log(`${lenses.length} lenses (${withD} distortion, ${withV} vignetting), ${json.length} bytes json, ${fs.statSync(out).size} bytes gz`);
