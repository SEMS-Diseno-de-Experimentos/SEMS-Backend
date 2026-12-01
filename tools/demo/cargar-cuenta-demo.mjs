#!/usr/bin/env node
// Crea una cuenta de demostracion con datos realistas, usando solo la API publica.
//
// Para presentar SEMS hace falta una cuenta que ya tenga un mes de historia:
// una cuenta recien creada muestra paneles vacios. El sembrado que trae el
// backend (SEED_DEMO_DATA) llena TODA cuenta nueva, asi que no sirve en
// produccion. Este script crea una sola cuenta, por los mismos endpoints que usa
// un cliente, de modo que lo que se ve en la demo es lo que el producto hace.
//
// Uso (Node 18+):
//   SEMS_API=https://sems-backend-diseno.onrender.com \
//   DEMO_EMAIL=demo.sems@example.com DEMO_PASSWORD='...' \
//   node tools/demo/cargar-cuenta-demo.mjs
//
// La contrasena se pasa por variable de entorno y no se escribe en el codigo.
// Si la cuenta ya existe, el script se detiene sin tocar nada.

const API = process.env.SEMS_API ?? "http://localhost:8080";
const EMAIL = process.env.DEMO_EMAIL;
const PASSWORD = process.env.DEMO_PASSWORD;
const DIAS = Number(process.env.DEMO_DAYS ?? 30);
const PASO_HORAS = 3;          // una lectura por equipo cada 3 horas
const EN_PARALELO = 6;         // peticiones simultaneas al cargar lecturas

if (!EMAIL || !PASSWORD) {
  console.error("Faltan DEMO_EMAIL y DEMO_PASSWORD");
  process.exit(1);
}

let token = "";
async function llamar(metodo, ruta, cuerpo, esperado = [200, 201, 204]) {
  for (let intento = 1; ; intento++) {
    const r = await fetch(API + ruta, {
      method: metodo,
      headers: {
        "Content-Type": "application/json",
        ...(token ? { Authorization: `Bearer ${token}` } : {}),
      },
      body: cuerpo === undefined ? undefined : JSON.stringify(cuerpo),
    });
    const texto = await r.text();
    if (esperado.includes(r.status)) return texto ? JSON.parse(texto) : null;
    // Render puede devolver 502/503 mientras despierta la instancia.
    if (r.status >= 500 && intento < 4) {
      await new Promise((ok) => setTimeout(ok, 2000 * intento));
      continue;
    }
    throw new Error(`${metodo} ${ruta} -> ${r.status} ${texto.slice(0, 200)}`);
  }
}

// ---------------------------------------------------------------- cuenta
const alta = await fetch(API + "/api/v1/auth/register", {
  method: "POST",
  headers: { "Content-Type": "application/json" },
  body: JSON.stringify({
    emailAddress: EMAIL, password: PASSWORD,
    fullName: "Lucía Paredes", segment: "INDEPENDENT",
  }),
});
if (alta.status === 409) {
  console.error(`La cuenta ${EMAIL} ya existe; no se modifica.`);
  process.exit(2);
}
if (!alta.ok) throw new Error(`register -> ${alta.status} ${await alta.text()}`);
const sesion = await alta.json();
token = sesion.token;
const userId = sesion.userId;
console.log("cuenta creada", userId);

// Plan Pro: es el que desbloquea el desglose por zona, los avisos de demanda y
// los reportes de hora punta, que son lo que se quiere ensenar.
const planes = await llamar("GET", "/api/v1/subscription-plans");
const pro = planes.find((p) => p.Name === "Pro");
const [suscripcion] = await llamar("GET", `/api/v1/subscriptions/users/${userId}`);
if (pro && suscripcion) {
  await llamar("PATCH", `/api/v1/subscriptions/${suscripcion.SubscriptionID}/change-plan`,
    { new_plan_id: pro.PlanID });
}

// ------------------------------------------------- organizacion y local
const ruc = "20" + String(Math.floor(1e8 + Math.random() * 9e8));
const org = await llamar("POST", "/api/v1/organizations", {
  legal_name: "Minimarket La Despensa S.A.C.", trade_name: "La Despensa",
  tax_id: ruc, business_type: "SUPERMARKET", owner_user_id: userId,
});
const CONTRATADA_KW = 45;
const local = await llamar("POST", `/api/v1/organizations/${org.organization_id}/sites`, {
  site_code: "LD-MIR", name: "La Despensa Miraflores", address: "Av. José Pardo 610",
  district: "Miraflores", floor_area_m2: 450, contracted_power_kw: CONTRATADA_KW,
  tariff_category: "MT2",
});
const siteId = local.site_id;

const zonas = {};
for (const [clave, nombre, tipo] of [
  ["frio", "Cámaras de frío", "COLD_STORAGE"],
  ["sala", "Sala de ventas", "SALES_FLOOR"],
  ["cocina", "Cocina y panadería", "KITCHEN"],
  ["clima", "Climatización", "HVAC"],
]) {
  const z = await llamar("POST", `/api/v1/sites/${siteId}/zones`, { name: nombre, zone_type: tipo });
  const m = await llamar("POST", "/api/v1/energy-meters", {
    user_id: userId, site_id: siteId, zone_id: z.zone_id,
    meter_serial: `LD-${clave.toUpperCase()}-${Date.now() % 100000}`,
    model: "EOS-3F", brand: "EOS", location: nombre,
    firmware_version: "1.4.2", max_power_watts: 60000,
  });
  zonas[clave] = { zoneId: z.zone_id, meterId: m.id ?? m.meter_id };
}

// ------------------------------------------------------------- equipos
// kW medios por hora de Lima. El frio no para; la climatizacion sigue al sol;
// el horno trabaja de madrugada para tener pan a la apertura.
const abierto = (h) => h >= 7 && h < 23;
const EQUIPOS = [
  { nombre: "Cámara de frío 1", tipo: "REFRIGERATION", marca: "Bohn", modelo: "BHT-040", zona: "frio",
    kw: (h) => 4.4 + (abierto(h) ? 0.6 : 0) },
  { nombre: "Cámara de frío 2", tipo: "REFRIGERATION", marca: "Bohn", modelo: "BHT-030", zona: "frio",
    kw: (h) => 3.6 + (abierto(h) ? 0.5 : 0) },
  { nombre: "Exhibidores refrigerados", tipo: "REFRIGERATION", marca: "Imbera", modelo: "VR-17", zona: "sala",
    kw: (h) => 2.0 + (abierto(h) ? 0.4 : 0) },
  { nombre: "Climatización central", tipo: "HVAC", marca: "Carrier", modelo: "50TC-08", zona: "clima",
    kw: (h) => (h >= 9 && h < 21 ? 9 + 6 * Math.sin(((h - 9) / 12) * Math.PI) : 0) },
  { nombre: "Iluminación de sala", tipo: "LIGHTING", marca: "Philips", modelo: "CoreLine", zona: "sala",
    kw: (h) => (abierto(h) ? 3.4 : 0.4) },
  { nombre: "Horno de panadería", tipo: "MACHINERY", marca: "Rational", modelo: "iCombi 10", zona: "cocina",
    kw: (h) => (h >= 4 && h < 10 ? 6.5 : h >= 15 && h < 18 ? 3 : 0) },
  { nombre: "Cajas y POS", tipo: "OTHER", marca: "Epson", modelo: "TM-T88", zona: "sala",
    kw: (h) => (abierto(h) ? 0.45 : 0.05) },
];
for (const [i, e] of EQUIPOS.entries()) {
  const d = await llamar("POST", "/api/v1/device-management/devices", {
    externalDeviceCode: `LD-${Date.now()}-${i}`, userId, siteId, zoneId: zonas[e.zona].zoneId,
    deviceName: e.nombre, deviceType: e.tipo, brand: e.marca, model: e.modelo,
    connectionProtocol: "WIFI",
  });
  e.deviceId = d.deviceId;
}
console.log("local, 4 zonas, 4 medidores y", EQUIPOS.length, "equipos creados");

// -------------------------------------------------- avisos antes de cargar
// La regla y el umbral van antes que las lecturas para que estas los disparen
// como en la vida real.
await llamar("POST", "/api/v1/demand-rules", {
  site_id: siteId, user_id: userId, rule_name: "Potencia contratada 45 kW",
  contracted_power_kw: CONTRATADA_KW, warning_percent: 85,
});
const clima = EQUIPOS.find((e) => e.tipo === "HVAC");
await llamar("POST", "/api/v1/thresholds", {
  user_id: userId, device_id: clima.deviceId, threshold_name: "Climatización fuera de rango",
  metric: "energy_kwh", operator: ">", threshold_value: 48, active: true,
});

// ------------------------------------------------------------ lecturas
// Hora de Lima = UTC-5. Ruido de +-8 % y dias calurosos que exigen mas a la
// climatizacion, para que la serie no sea una linea perfecta.
const LIMA_MS = 5 * 3600 * 1000;
const ahora = Date.now();
const inicio = new Date(ahora - DIAS * 86400000);
inicio.setUTCMinutes(0, 0, 0);
const pendientes = [];
let semilla = 7;
const azar = () => ((semilla = (semilla * 16807) % 2147483647) / 2147483647);
for (let t = inicio.getTime(); t < ahora; t += PASO_HORAS * 3600000) {
  const dia = Math.floor((t - inicio.getTime()) / 86400000);
  const calor = dia % 7 === 4 || dia % 11 === 3 ? 1.35 : 1;
  for (const e of EQUIPOS) {
    let kwh = 0;
    let picoKw = 0;
    for (let k = 0; k < PASO_HORAS; k++) {
      const horaLima = new Date(t + k * 3600000 - LIMA_MS).getUTCHours();
      const base = e.kw(horaLima) * (e === clima ? calor : 1);
      const kw = base * (0.92 + azar() * 0.16);
      kwh += kw;
      picoKw = Math.max(picoKw, kw);
    }
    if (kwh <= 0.01) continue;
    pendientes.push({
      user_id: userId, meter_id: zonas[e.zona].meterId, device_id: e.deviceId,
      power_watts: Math.round(picoKw * 1000), voltage: 380, current: +(picoKw * 1000 / (380 * 1.732)).toFixed(1),
      frequency: 60, energy_kwh: +kwh.toFixed(3), timestamp: new Date(t + PASO_HORAS * 3600000).toISOString(),
      reading_type: "real_time", phase: "three",
    });
  }
}
let hechas = 0;
async function trabajador() {
  while (pendientes.length) {
    const lectura = pendientes.shift();
    if (new Date(lectura.timestamp).getTime() > ahora) continue;
    await llamar("POST", "/api/v1/energy-readings", lectura);
    if (++hechas % 200 === 0) console.log(`  ${hechas} lecturas`);
  }
}
const total = pendientes.length;
await Promise.all(Array.from({ length: EN_PARALELO }, trabajador));
console.log(`${hechas} de ${total} lecturas cargadas`);

// Dos picos de demanda del local: uno que se acerca al limite y otro que lo
// pasa. Son los que el gerente habria visto llegar en el celular.
await llamar("POST", `/api/v1/sites/${siteId}/demand-evaluations`, { demand_kw: 39.6 });
await llamar("POST", `/api/v1/sites/${siteId}/demand-evaluations`, { demand_kw: 47.2 });

// --------------------------------------------------------------- metas
await llamar("PUT", `/api/v1/users/${userId}/goals`, {
  monthly_goal_kwh: 12500,
  device_goals: [
    { device_id: clima.deviceId, monthly_goal_kwh: 2600 },
    { device_id: EQUIPOS[0].deviceId, monthly_goal_kwh: 3600 },
    { device_id: EQUIPOS[5].deviceId, monthly_goal_kwh: 900 },
  ],
});

console.log("Cuenta de demostracion lista:", EMAIL);
