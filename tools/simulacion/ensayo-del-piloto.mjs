// Ensayo del piloto de alertas de demanda con datos SINTETICOS.
//
// Para que sirve: comprobar, antes del piloto real, que el experimento E1/E2
// funciona de punta a punta (episodios, sorteo de brazos, avisos, panel) y que
// el analisis detecta un efecto cuando existe y no lo inventa cuando no existe.
//
// Para que NO sirve: no es evidencia de que el aviso funcione. Las respuestas de
// los "responsables" las decide este script con probabilidades fijadas a mano.
// Sus resultados se presentan siempre como simulacion.
//
// Uso (contra una base aparte, nunca produccion):
//   API=http://localhost:8081 ANALISTA=analista.piloto@energix.test node ensayo-del-piloto.mjs
//
// El servidor debe tener EXPERIMENT_ANALYST_EMAILS con el correo del analista.

const API = (process.env.API ?? 'http://localhost:8081') + '/api/v1';
const ANALISTA = process.env.ANALISTA ?? 'analista.piloto@energix.test';
const CLAVE = 'Ensayo-Piloto-2026';
const SEMILLA = Number(process.env.SEMILLA ?? 20261201);

if (/onrender\.com|vercel\.app/.test(API)) {
  throw new Error('Este ensayo escribe datos sinteticos: no se ejecuta contra produccion.');
}

// ------------------------------------------------------------ azar con semilla
// mulberry32: el mismo numero de semilla da exactamente el mismo ensayo.
let estado = SEMILLA >>> 0;
const azar = () => {
  estado = (estado + 0x6d2b79f5) >>> 0;
  let t = estado;
  t = Math.imul(t ^ (t >>> 15), t | 1);
  t ^= t + Math.imul(t ^ (t >>> 7), t | 61);
  return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
};
const entre = (a, b) => a + (b - a) * azar();

// ------------------------------------------------------------------ el modelo
// Probabilidad de que la demanda baje del umbral dentro de 30 minutos, por
// brazo. Los valores del escenario "con efecto" son los del diseno (8.2.5):
// 0.15 sin aviso, y 0.60 con aviso (repartido en 0.55 para A y 0.65 para B).
const ESCENARIOS = [
  {
    clave: 'sin-efecto',
    nombre: 'Escenario B: el aviso no cambia nada',
    // Ventana mas antigua: de hace 63 a hace 35 dias.
    desdeDias: 63,
    p: { CONTROL: 0.15, A: 0.15, B: 0.15 },
  },
  {
    clave: 'con-efecto',
    nombre: 'Escenario A: el aviso funciona como supone H1',
    // Ventana reciente: de hace 30 a hace 2 dias.
    desdeDias: 30,
    p: { CONTROL: 0.15, A: 0.55, B: 0.65 },
  },
];

// Tres locales como los del diseno (8.2.4): dos de cadena y uno independiente.
// El ajuste por local hace que los episodios de un mismo local se parezcan,
// que es lo que el panel corrige con la correlacion intraclase.
const LOCALES = [
  { codigo: 'PIL-CAD-1', nombre: 'Cadena · Los Olivos', kw: 200, zona: 'Sala de ventas', ajuste: +0.06, episodiosSemana: 8 },
  { codigo: 'PIL-CAD-2', nombre: 'Cadena · Surco', kw: 160, zona: 'Panaderia', ajuste: 0.0, episodiosSemana: 8 },
  { codigo: 'PIL-IND-1', nombre: 'Independiente · Miraflores', kw: 60, zona: 'Sala de ventas', ajuste: -0.06, episodiosSemana: 7 },
];
const SEMANAS = 4;
const PROB_PICO_SOBRE_CONTRATADO = 0.06; // dispara el corte de seguridad en control

// ------------------------------------------------------------------ http
async function llamar(metodo, ruta, token, cuerpo) {
  const r = await fetch(API + ruta, {
    method: metodo,
    headers: { 'Content-Type': 'application/json', ...(token ? { Authorization: `Bearer ${token}` } : {}) },
    body: cuerpo ? JSON.stringify(cuerpo) : undefined,
  });
  const texto = await r.text();
  if (!r.ok) throw new Error(`${metodo} ${ruta} -> ${r.status} ${texto.slice(0, 200)}`);
  try { return JSON.parse(texto); } catch { return texto; }
}

async function cuenta(correo, nombre) {
  try {
    return await llamar('POST', '/auth/register', null, { fullName: nombre, emailAddress: correo, password: CLAVE });
  } catch {
    return llamar('POST', '/auth/login', null, { emailAddress: correo, password: CLAVE });
  }
}

const ruc = () => '20' + String(Math.floor(azar() * 1e9)).padStart(9, '0');

// Un local listo para el piloto: organizacion, local, zona, medidor en la zona,
// regla de demanda al 85 % y consentimiento.
async function prepararLocal(def, i) {
  const s = await cuenta(`responsable.piloto${i + 1}@energix.test`, `Responsable piloto ${i + 1}`);
  const t = s.token;
  const org = await llamar('POST', '/organizations', t, {
    legal_name: `${def.nombre} S.A.C.`, trade_name: null, tax_id: ruc(),
    business_type: 'SUPERMARKET', owner_user_id: s.userId,
  });
  const local = await llamar('POST', `/organizations/${org.organization_id}/sites`, t, {
    site_code: def.codigo, name: def.nombre, address: 'Lima', district: 'Lima',
    floor_area_m2: 800, contracted_power_kw: def.kw, tariff_category: 'MT2',
  });
  const zona = await llamar('POST', `/sites/${local.site_id}/zones`, t, { name: def.zona, zone_type: 'SALES_FLOOR' });
  const medidor = await llamar('POST', '/energy-meters', t, {
    user_id: s.userId, site_id: local.site_id, zone_id: zona.zone_id, meter_serial: `SIM-${def.codigo}`,
    model: 'EOS-3F', brand: 'EOS', location: 'Tablero general', firmware_version: '1.0.0', max_power_watts: 500000,
  });
  await llamar('POST', '/demand-rules', t, {
    site_id: local.site_id, user_id: s.userId, rule_name: 'Potencia contratada',
    contracted_power_kw: def.kw, warning_percent: 85,
  });
  await llamar('PUT', `/experiments/demand-alerts/sites/${local.site_id}/enrollment`, t, { consent: true });
  return { ...def, token: t, userId: s.userId, siteId: local.site_id, meterId: medidor.id };
}

async function lectura(local, kw, cuando) {
  await llamar('POST', '/energy-readings', local.token, {
    user_id: local.userId, meter_id: local.meterId, power_watts: Math.round(kw * 1000),
    voltage: 380, current: (kw * 1000) / 380, frequency: 60, energy_kwh: kw / 12,
    timestamp: cuando.toISOString(), reading_type: 'real_time', phase: 'three',
  });
}

// El brazo lo sortea el servidor; el ensayo lo lee del CSV del analista para
// decidir como "responde" la persona. El servidor no sabe que es un ensayo.
async function brazoDe(analista, siteId, inicio) {
  const csv = await llamar('GET', `/experiments/demand-alerts/episodes.csv?from=${new Date(inicio.getTime() - 60000).toISOString()}&to=${new Date(inicio.getTime() + 60000).toISOString()}`, analista);
  const fila = String(csv).trim().split('\n').slice(1).map((l) => l.split(',')).find((c) => c[1] === siteId);
  return fila?.[2] ?? null;
}

async function episodio(local, analista, inicio, p) {
  const umbral = local.kw * 0.85;
  const minuto = (m) => new Date(inicio.getTime() + m * 60000);

  await lectura(local, umbral * entre(0.80, 0.92), minuto(-10));
  await lectura(local, umbral * entre(1.01, 1.08), minuto(0));
  const brazo = await brazoDe(analista, local.siteId, inicio);
  if (!brazo) throw new Error(`no se encontro el episodio de ${local.codigo} en ${inicio.toISOString()}`);

  const prob = Math.min(0.95, Math.max(0.02, p[brazo] + local.ajuste));
  const reacciona = azar() < prob;
  // Quien reacciona lo hace entre 3 y 28 minutos despues; quien no, la carga
  // baja sola despues de la ventana de 30 minutos.
  const bajada = reacciona ? Math.round(entre(3, 28)) : Math.round(entre(34, 50));
  const pico = brazo === 'CONTROL' && azar() < PROB_PICO_SOBRE_CONTRATADO;

  for (let m = 5; m < bajada; m += 5) {
    const kw = pico && m === 5 ? local.kw * entre(1.01, 1.05) : umbral * entre(1.0, 1.06);
    await lectura(local, kw, minuto(m));
  }
  await lectura(local, umbral * entre(0.78, 0.94), minuto(bajada));
  await lectura(local, umbral * entre(0.75, 0.92), minuto(bajada + 1));
  return brazo;
}

// Episodios en horario comercial de Lima (10:00 a 21:00, UTC-5), al menos dos
// horas separados entre si dentro del mismo local.
function horarios(desdeDias, porSemana) {
  const total = porSemana * SEMANAS;
  const inicio = Date.now() - desdeDias * 86400000;
  const fin = inicio + SEMANAS * 7 * 86400000;
  const lista = [];
  while (lista.length < total) {
    const dia = Math.floor(entre(0, SEMANAS * 7));
    const horaLima = entre(10, 20.5);
    const t = new Date(inicio + dia * 86400000);
    t.setUTCHours(0, 0, 0, 0);
    const cuando = new Date(t.getTime() + (horaLima + 5) * 3600000);
    if (cuando.getTime() > fin) continue;
    if (lista.every((x) => Math.abs(x - cuando) > 2 * 3600000)) lista.push(cuando);
  }
  return lista.sort((a, b) => a - b);
}

// --------------------------------------------------------------------- main
const analista = (await cuenta(ANALISTA, 'Analista del piloto')).token;
const locales = [];
for (const [i, def] of LOCALES.entries()) locales.push(await prepararLocal(def, i));
console.log(`Semilla ${SEMILLA}. Locales inscritos: ${locales.map((l) => l.codigo).join(', ')}`);

for (const esc of ESCENARIOS) {
  const conteo = { CONTROL: 0, A: 0, B: 0 };
  for (const local of locales) {
    for (const cuando of horarios(esc.desdeDias, local.episodiosSemana)) {
      conteo[await episodio(local, analista, cuando, esc.p)]++;
    }
  }
  const desde = new Date(Date.now() - esc.desdeDias * 86400000);
  const hasta = new Date(desde.getTime() + SEMANAS * 7 * 86400000 + 86400000);
  const r = await llamar('GET', `/experiments/demand-alerts/results?from=${desde.toISOString()}&to=${hasta.toISOString()}`, analista);
  console.log(`\n== ${esc.nombre} (${desde.toISOString().slice(0, 10)} a ${hasta.toISOString().slice(0, 10)})`);
  console.log(`   episodios sorteados: ${JSON.stringify(conteo)}  excluidos por seguridad: ${r.episodes_excluded}`);
  for (const a of r.arms) {
    console.log(`   ${a.arm.padEnd(8)} n=${String(a.episodes).padStart(3)}  a tiempo=${String(a.recovered_on_time).padStart(3)}  tasa=${(a.rate * 100).toFixed(1)}%  IC95=[${(a.ci_low * 100).toFixed(1)}; ${(a.ci_high * 100).toFixed(1)}]  mediana=${a.median_minutes_to_recovery ?? '-'} min`);
  }
  for (const c of r.comparisons) {
    console.log(`   ${c.name}: dif=${(c.difference * 100).toFixed(1)} pp  IC95=[${(c.ci_low * 100).toFixed(1)}; ${(c.ci_high * 100).toFixed(1)}]  p_Fisher=${c.p_value_fisher}  n requerido=${c.required_per_group}  -> ${c.reading}`);
  }
  console.log(`   agrupamiento: ICC=${r.clustering.icc}  efecto de diseno=${r.clustering.design_effect}`);
}
