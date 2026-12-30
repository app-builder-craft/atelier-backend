import { readFileSync } from 'node:fs'
import { createServer, request } from 'node:http'
import { once } from 'node:events'
import { dirname, resolve } from 'node:path'
import { randomBytes } from 'node:crypto'
import { setTimeout as attendre } from 'node:timers/promises'
import { isDeepStrictEqual } from 'node:util'
import { test as playwright } from '@playwright/test'
import Ajv2020 from 'ajv/dist/2020.js'
import addFormats from 'ajv-formats'
import { parse } from 'yaml'
import pg from 'pg'
import { banc, donnees, etat, service } from './banc.mjs'

// Chaque réponse respecte le contrat gelé et celui que la pile publie pour l'écran.
const contrats = {
  prevu: parse(readFileSync(new URL('../contrat-prevu.yaml', import.meta.url), 'utf8')),
  exporte: JSON.parse(readFileSync(resolve(dirname(process.env.STUDIO_BANC), 'contrat.json'), 'utf8')),
}
const ajv = addFormats(new Ajv2020())
const adresse = nom => `https://studio-lucioles.example/${nom}`
const local = (nom, schema) => JSON.parse(JSON.stringify(schema, (cle, valeur) => cle === '$ref'
  ? adresse(nom) + valeur.replace('#/components/schemas/', '#/$defs/') : valeur))
for (const [nom, contrat] of Object.entries(contrats)) {
  ajv.addSchema({ $defs: local(nom, contrat.components.schemas) }, adresse(nom))
}
const validateurs = new Map()
const pool = new pg.Pool({ connectionTimeoutMillis: 3000, statement_timeout: 8000, lock_timeout: 6500,
  application_name: 'studio-essais', idleTimeoutMillis: 1000 })
const fictif = 'studio-jeton-inconnu'
const personnes = Object.fromEntries(donnees.personnes.map(p => [p.identifiant, p]))
const interne = /\b(?:SQLSTATE|stack\s*trace|traceback|check_violation|select\s+.+\s+from|insert\s+into|delete\s+from|update\s+\S+\s+set)\b|(?:\bat\s+[^\n]+:\d+:\d+|\b[A-Z]:\\|\/(?:Users|home|var|tmp|app|srv|opt|etc)\/|\.[a-z]{1,8}:\d+)/i

function exige(ok, message, categorie = 'ATTENTE MANQUÉE') {
  if (!ok) throw new Error(`${categorie} · ${message}`)
}
function egal(obtenu, attendu, message, categorie) {
  exige(isDeepStrictEqual(obtenu, attendu), message, categorie)
}
const panne = (ok, message) => exige(ok, message, 'PANNE DU BANC')
function verifierEnsemble(...verifications) {
  const erreurs = []
  for (const verification of verifications) {
    try { verification() } catch (e) { erreurs.push(e) }
  }
  if (erreurs.length === 1) throw erreurs[0]
  if (erreurs.length) throw new AggregateError(erreurs, erreurs.map(e => e.message).join('\n'))
}

export const test = playwright.extend({
  proche: [false, { option: true }],
  studio: async ({ proche }, utiliser) => {
    const description = etat()
    const jetons = new Set([fictif])
    const avant = (await banc('preparer', ...(proche ? ['--proche'] : []))) ?? {}
    const t = Date.parse(avant.instant)
    panne(Number.isFinite(t) && Math.abs(Date.now() - t) < 10000, 'instant de préparation')
    for (const c of donnees.creneaux) {
      const minutes = proche && c.creneau.endsWith('-proche') ? donnees.debutProcheMinutes : c.debut
      panne(avant.debuts?.[c.creneau]?.endsWith('Z') &&
        Date.parse(avant.debuts[c.creneau]) === t + 60000 * minutes, `début préparé de ${c.creneau}`)
    }
    const studio = new Studio(description, avant.debuts, jetons)
    egal(await studio.base(), { reservations: [], traces: [] }, 'préparation de la base', 'PANNE DU BANC')
    await utiliser(studio)
  },
})

export const entree = nom => ({ identifiant: nom, mot_de_passe: personnes[nom].mot_de_passe })
export const faux = identifiant => ({ identifiant, mot_de_passe: 'FAUX' })
export const confirmation = creneau => ({ creneau, etat: 'réservé par moi' })
export const requete = {
  entrer: corps => demande('POST', '/sessions', corps),
  lister: (jeton, suffixe = '') => demande('GET', '/creneaux' + suffixe, undefined, jeton),
  reserver: (jeton, creneau = 'nord-proche') => demande('POST', '/reservations', { creneau }, jeton),
  corpsReservation: (jeton, corps) => demande('POST', '/reservations', corps, jeton),
  sortir: jeton => demande('DELETE', '/sessions', undefined, jeton),
}
export { attendre, banc, donnees, etat, fictif, service, exige, egal, panne }

function demande(methode, chemin, corps, jeton) {
  const headers = { accept: 'application/json, application/problem+json', connection: 'close' }
  if (jeton !== undefined) headers.authorization = 'Bearer ' + jeton
  if (corps !== undefined) headers['content-type'] = 'application/json'
  return { methode, chemin, headers, body: typeof corps === 'string' ? corps : JSON.stringify(corps) }
}

// Un service peut refuser un corps démesuré sans le lire, puis fermer la connexion : envoyé d'un bloc,
// ce corps ferait perdre la réponse. Il part donc par morceaux, et s'arrête dès qu'elle arrive.
async function appelDemesure(adresse, { methode, chemin, headers, body }) {
  const octets = Buffer.from(body)
  const envoi = request(adresse + chemin, {
    method: methode, headers: { ...headers, 'content-length': octets.length }, signal: AbortSignal.timeout(11000),
  })
  envoi.on('error', () => {}) // Une coupure avant la réponse est signalée par once.
  let recue = false
  const reponse = once(envoi, 'response').finally(() => { recue = true })
  reponse.catch(() => {})
  envoi.flushHeaders()
  await Promise.race([reponse.catch(() => {}), attendre(300)])
  for (let i = 0; i < octets.length && !recue; i += 65536) {
    envoi.write(octets.subarray(i, i + 65536))
    await attendre(1)
  }
  if (!recue) envoi.end()
  const [r] = await reponse
  const recus = []
  for await (const morceau of r) recus.push(morceau)
  envoi.destroy()
  const corps = Buffer.concat(recus)
  return { statut: r.statusCode, headers: new Headers(r.headers), octets: corps, texte: corps.toString('utf8') }
}

async function appel(adresse, { methode, chemin, headers, body }) {
  if (body?.length > 1024 * 1024) return appelDemesure(adresse, { methode, chemin, headers, body })
  const r = await fetch(adresse + chemin, {
    method: methode, headers, body, redirect: 'manual', signal: AbortSignal.timeout(11000),
  })
  const octets = Buffer.from(await r.arrayBuffer())
  return { statut: r.status, headers: r.headers, octets, texte: octets.toString('utf8') }
}

function verifier(reponse, demande, statuts, media, categorie) {
  exige([statuts].flat().includes(reponse.statut), `HTTP ${reponse.statut}, attendu ${statuts}`, categorie)
  if (reponse.statut === 204) {
    for (const nom of Object.keys(contrats)) decrite(nom, demande, 204, categorie)
    exige(reponse.octets.length === 0 && !reponse.headers.has('content-length') &&
      !reponse.headers.has('transfer-encoding'), '204 vide', categorie)
    return
  }
  exige(reponse.headers.get('content-type')?.split(';')[0].trim().toLowerCase() === media, `type ${media}`, categorie)
  let corps
  try { corps = JSON.parse(reponse.texte) } catch { exige(false, 'corps JSON illisible', categorie) }
  for (const nom of Object.keys(contrats)) {
    const valider = validateur(nom, demande, reponse.statut, media, categorie)
    exige(valider(corps), `contrat ${nom} · ${ajv.errorsText(valider.errors)}`, categorie)
  }
  return corps
}

function decrite(nom, demande, statut, categorie) {
  const chemin = demande.chemin.split('?')[0], methode = demande.methode.toLowerCase()
  const reponse = contrats[nom].paths[chemin]?.[methode]?.responses[statut]
  exige(reponse, `réponse non décrite dans le contrat ${nom} : ${methode} ${chemin} ${statut}`, categorie)
  return reponse.$ref ? reponse.$ref.slice(2).split('/').reduce((objet, segment) => objet[segment], contrats[nom]) : reponse
}

function validateur(nom, demande, statut, media, categorie) {
  const cle = [nom, demande.chemin.split('?')[0], demande.methode, statut, media].join(' ')
  if (!validateurs.has(cle)) {
    const schema = decrite(nom, demande, statut, categorie).content?.[media]?.schema
    exige(schema, `corps non décrit dans le contrat ${nom} : ${cle}`, categorie)
    try { validateurs.set(cle, ajv.compile(local(nom, schema))) } catch (e) { panne(false, `schéma du contrat ${nom} · ${e.message}`) }
  }
  return validateurs.get(cle)
}

function contient(texte, valeur) {
  return new RegExp(`(?<![\\p{L}\\p{N}_])${RegExp.escape(valeur)}(?![\\p{L}\\p{N}_])`, 'iu').test(texte)
}

class Studio {
  constructor(description, debuts, jetons) {
    Object.assign(this, { description, debuts, jetons })
  }
  async base() {
    const connexion = await pool.connect().catch(e => { throw new Error('PANNE DU BANC · PostgreSQL · ' + e.message) })
    try {
      await connexion.query('BEGIN ISOLATION LEVEL REPEATABLE READ READ ONLY')
      const lire = async (cle, lien) => (await connexion.query(
        `SELECT id::text, client, creneau, personne, date::text ${lien}
         FROM (${this.description.lectures[cle].trim().replace(/;$/, '')}) lecture
         ORDER BY client, id::text`
      )).rows
      return { reservations: await lire('reservations', ''), traces: await lire('traces', ', reservation::text') }
    } catch (e) {
      throw new Error('PANNE DU BANC · lectures PostgreSQL · ' + e.message)
    } finally {
      try { await connexion.query('ROLLBACK') } finally { connexion.release() }
    }
  }
  discret(reponse, valeurs, corps = reponse.texte, categorie) {
    const parcourir = valeur => {
      if (!valeur || typeof valeur !== 'object') return [String(valeur)]
      return Object.entries(valeur).flatMap(([cle, enfant]) => [cle, ...parcourir(enfant)])
    }
    for (const zone of [parcourir(corps), [...reponse.headers].flat()]) {
      for (const valeur of zone) {
        let texte = valeur
        try { texte += ' ' + decodeURIComponent(valeur) } catch { /* Valeur non encodée. */ }
        exige(!interne.test(texte) && !valeurs.some(v => contient(texte, v)) &&
          ![...this.jetons].some(j => contient(texte, j)), 'donnée privée ou interne dans le corps ou les en-têtes', categorie)
      }
    }
  }
  prive() {
    return donnees.personnes.flatMap(p => [p.identifiant, p.mot_de_passe])
  }
  refusEmis(reponse, appel, statut, type) {
    const categorie = 'REFUS MANQUÉ'
    let corps
    verifierEnsemble(
      () => { corps = this.probleme(reponse, appel, statut, type, categorie) },
      () => this.discret(reponse, [
        ...this.prive(), ...donnees.clients, ...donnees.creneaux.map(c => c.creneau),
        ...Object.values(this.description.tables).map(nom => nom.split('.').at(-1).replaceAll('"', '')),
      ], corps ?? reponse.texte, categorie),
    )
  }
  probleme(reponse, appel, statut, type, categorie) {
    const corps = verifier(reponse, appel, statut, 'application/problem+json', categorie)
    egal(corps.type, 'urn:studio:' + (type[reponse.statut] ?? type), 'type du problème', categorie)
    egal(corps.status, reponse.statut, 'status du problème', categorie)
    if (reponse.statut === 401) {
      exige(/^Bearer(?:\s|$)/i.test(reponse.headers.get('www-authenticate') ?? ''), 'WWW-Authenticate Bearer', categorie)
    }
    if (reponse.statut === 429) echeance(reponse)
    return corps
  }
  async envoyer(demande, voie = 0) {
    try { return await appel(this.description.adresses[voie], demande) } catch (e) {
      throw new Error('PANNE DU BANC · transport HTTP · ' + e.message)
    }
  }
  async refus(demande, statut, type) {
    const avant = await this.base()
    const reponse = await this.envoyer(demande)
    const apres = await this.base()
    verifierEnsemble(
      () => this.refusEmis(reponse, demande, statut, type),
      () => egal(apres, avant, 'écriture malgré le refus dans la base des deux clients', 'REFUS MANQUÉ'),
    )
    return reponse
  }
  async sansEcriture(demande, attendu, statut = 200) {
    const avant = await this.base()
    const reponse = await this.envoyer(demande)
    egal(await this.base(), avant, 'réservations et traces inchangées dans les deux clients')
    egal(verifier(reponse, demande, statut, 'application/json'), attendu, 'corps de succès exact')
    this.discret(reponse, [...this.prive(), ...donnees.clients], null)
    return reponse
  }
  async entrer(nom) {
    const demande = requete.entrer(entree(nom))
    const avant = await this.base()
    const reponse = await this.envoyer(demande)
    const corps = verifier(reponse, demande, 200, 'application/json')
    const droits = donnees.droits[personnes[nom].profil]
    egal(corps, { jeton: corps.jeton, personne: { identifiant: nom },
      menu: [{ titre: 'Studio', chemin: '/studio', actions: droits.actions }], chemins: droits.chemins },
    'session, menu, chemins et actions')
    exige(corps.jeton.trim() && !this.jetons.has(corps.jeton), 'jeton neuf, opaque et non vide')
    this.jetons.add(corps.jeton)
    this.discret(reponse, [...this.prive(), ...donnees.clients], null)
    egal(await this.base(), avant, 'une connexion laisse les réservations et traces intactes')
    return corps.jeton
  }
  async lister(jeton, vue = 'Libre', suffixe = '') {
    const noms = { Sud: ['sud-proche', 'commun'], SudCommence: ['commun'] }[vue] ?? ['nord-proche', 'nord-suivant', 'commun']
    const attendus = noms.map((creneau, i) => ({
      creneau, debut: this.debuts[creneau],
      etat: (i === 0 && { Moi: 'réservé par moi', Autre: 'réservé' }[vue]) || 'libre',
    }))
    const reponse = await this.sansEcriture(requete.lister(jeton, suffixe), attendus)
    this.discret(reponse, [...this.prive(), vue.startsWith('Sud') ? 'nord' : 'sud'], attendus)
  }
  async reserver(nom, jeton, creneau = 'nord-proche') {
    const demande = requete.reserver(jeton, creneau)
    const avant = await this.base()
    const debut = Date.now()
    const reponse = await this.envoyer(demande)
    this.confirmer(reponse, demande, creneau)
    await this.ajout(avant, nom, creneau, debut)
  }
  confirmer(reponse, demande, creneau = 'nord-proche') {
    egal(verifier(reponse, demande, 200, 'application/json'), confirmation(creneau), 'confirmation exacte')
    this.discret(reponse, [...this.prive(), ...donnees.clients.filter(c => !creneau.startsWith(c + '-'))])
  }
  async ajout(avant, personne, creneau, debut) {
    const apres = await this.base()
    const client = personnes[personne].client
    for (const [cle, lignes] of Object.entries(apres)) {
      const nouvelles = lignes.filter(r => !avant[cle].some(a => a.id === r.id && a.client === r.client))
      egal(nouvelles.length, 1, `une seule nouvelle ligne · ${cle}`)
      egal(lignes.filter(r => r !== nouvelles[0]), avant[cle], `lignes antérieures intactes · ${cle}`)
      const ligne = nouvelles[0]
      egal({ client: ligne.client, personne: ligne.personne, creneau: ligne.creneau },
        { client, personne, creneau }, `client, personne et créneau · ${cle}`)
      const date = Date.parse(ligne.date)
      exige(ligne.id && date >= debut - 1000 && date <= Date.now() + 1000, `identité et date de réussite · ${cle}`)
    }
    const reservation = apres.reservations.find(r => r.client === client && r.creneau === creneau)
    const trace = apres.traces.find(r => r.client === client && r.creneau === creneau)
    egal([trace.reservation, trace.date], [reservation.id, reservation.date], 'trace liée et datée comme la réservation')
  }
  async apresDebut(creneau) {
    await jusqua(Date.parse(this.debuts[creneau]), 60000)
  }
  // Chaque demande part quand la précédente attend déjà. `pendant` agit quand toutes attendent.
  async concurrence(demandes, envoyer = (d, i) => this.envoyer(d, i), pendant = () => {}) {
    const controle = await pool.connect()
    const appels = []
    try {
      const table = await relation(controle, this.description.tables.reservations)
      const [{ pid }] = (await controle.query('SELECT pg_backend_pid() AS pid')).rows
      await controle.query('BEGIN')
      await controle.query(`LOCK TABLE ${table} IN SHARE MODE`)
      let pids = []
      for (const [i, demande] of demandes.entries()) {
        appels.push(Promise.allSettled([envoyer(demande, i)]))
        const borne = performance.now() + 5000
        while (pids.length <= i && performance.now() < borne) {
          pids = (await pool.query(`
            WITH RECURSIVE bloques(pid) AS (
              VALUES ($1::integer)
              UNION
              SELECT a.pid FROM pg_stat_activity a JOIN bloques b ON b.pid = ANY(pg_blocking_pids(a.pid))
              WHERE a.datname = current_database() AND a.wait_event_type = 'Lock'
            )
            SELECT pid FROM bloques WHERE pid <> $1 ORDER BY pid`, [pid])).rows
          if (pids.length <= i) await attendre(25)
        }
      }
      exige(pids.length === 2, `deux attentes du même verrou requises, ${pids.length} observée(s)`)
      test.info().annotations.push({ type: 'verrous', description: `contrôle ${pid}, clients ${pids.map(p => p.pid).join(', ')}` })
      await pendant()
    } finally {
      try { await controle.query('ROLLBACK') } finally {
        controle.release()
        await Promise.all(appels)
      }
    }
    return (await Promise.all(appels)).flat().map(r => {
      if (r.status === 'rejected') throw r.reason
      return r.value
    })
  }
  async casserTrace(jouer) {
    const trace = await relation(pool, this.description.tables.traces)
    const reservation = await relation(pool, this.description.tables.reservations)
    const nom = 'preuve_' + randomBytes(6).toString('hex')
    const lectures = this.description.lectures.reservations.trim().replace(/;$/, '')
    await pool.query(`CREATE SCHEMA ${nom};
      CREATE SEQUENCE ${nom}.passage;
      CREATE FUNCTION ${nom}.noter() RETURNS trigger LANGUAGE plpgsql SECURITY DEFINER SET search_path FROM CURRENT AS $$
        BEGIN
          IF EXISTS (SELECT 1 FROM (${lectures}) lectures) THEN
            PERFORM nextval('${nom}.passage');
          END IF;
          RETURN NEW;
        END $$;
      CREATE TABLE ${nom}.validees (passage integer);
      CREATE FUNCTION ${nom}.garder() RETURNS trigger LANGUAGE plpgsql SECURITY DEFINER SET search_path FROM CURRENT AS $$
        BEGIN INSERT INTO ${nom}.validees VALUES (1); RETURN NEW; END $$;
      CREATE TRIGGER ${nom} AFTER INSERT ON ${reservation} FOR EACH ROW EXECUTE FUNCTION ${nom}.garder();
      CREATE TRIGGER ${nom} BEFORE INSERT ON ${trace} FOR EACH ROW EXECUTE FUNCTION ${nom}.noter();
      ALTER TABLE ${trace} ADD CONSTRAINT ${nom} CHECK (false) NOT VALID`)
    try {
      await jouer()
      const [marque] = (await pool.query(`SELECT last_value, is_called FROM ${nom}.passage`)).rows
      exige(marque.is_called && marque.last_value === '1', 'une tentative de trace après la réservation, sous contrainte CHECK (false)')
      // Une réservation validée puis effacée laisserait ici sa ligne.
      const [{ validees }] = (await pool.query(`SELECT count(*)::integer AS validees FROM ${nom}.validees`)).rows
      egal(validees, 0, 'la réservation a été validée avant l’échec de sa trace')
      test.info().annotations.push({ type: 'trace', description: 'insertion tentée avec la réservation présente, rien de validé' })
    } finally {
      await pool.query(`ALTER TABLE ${trace} DROP CONSTRAINT ${nom}; DROP TRIGGER ${nom} ON ${trace}; DROP TRIGGER ${nom} ON ${reservation}; DROP SCHEMA ${nom} CASCADE`)
    }
  }
}

async function relation(connexion, nom) {
  const [ligne] = (await connexion.query(`
    SELECT format('%I.%I', n.nspname, c.relname) AS nom FROM pg_class c
    JOIN pg_namespace n ON n.oid = c.relnamespace WHERE c.oid = to_regclass($1)`, [nom])).rows
  panne(ligne, 'table du banc introuvable')
  return ligne.nom
}

export function echeance(reponse) {
  const valeur = reponse.headers.get('retry-after')
  const date = /^\d+$/.test(valeur ?? '') ? Date.now() + Number(valeur) * 1000 : Date.parse(valeur)
  exige(Number.isFinite(date) && date >= Date.now() - 1000 && date <= Date.now() + 65000,
    'Retry-After valide et borné', 'REFUS MANQUÉ')
  return date
}

// Attend l'heure murale, celle du service. Une minuterie seule suit une autre
// horloge et peut finir trop tôt quand le système corrige la sienne.
export async function jusqua(date, maximum) {
  const fin = date + 120
  panne(Number.isFinite(fin) && fin - Date.now() <= maximum, 'attente hors borne')
  while (Date.now() < fin) await attendre(Math.max(1, fin - Date.now()))
}

// Le relais lit les octets émis, puis coupe le transport du client sur les 200.
export async function perdre(studio, scenario) {
  const captures = new Map()
  const relais = createServer(async (req, res) => {
    const voie = Number(req.url.split('/')[1])
    try {
      const morceaux = []
      for await (const morceau of req) morceaux.push(morceau)
      const reponse = await studio.envoyer(demande(req.method, '/reservations',
        Buffer.concat(morceaux).toString(), req.headers.authorization?.slice(7)), voie)
      captures.set(voie, reponse)
      if (reponse.statut === 200) res.destroy()
      else res.writeHead(reponse.statut, Object.fromEntries(reponse.headers)).end(reponse.octets)
    } catch (e) {
      captures.set(voie, e)
      res.destroy()
    }
  })
  relais.listen(Number(process.env.STUDIO_PORT_RELAIS ?? 8129), '127.0.0.1')
  await once(relais, 'listening').catch(e => panne(false, 'relais HTTP · ' + e.message))
  try {
    return await scenario(async (d, voie = 0) => {
      const reponse = await appel(`http://127.0.0.1:${relais.address().port}/${voie}`, d).catch(() => null)
      const emis = captures.get(voie)
      if (emis instanceof Error) throw emis
      panne(emis && (emis.statut === 200 ? reponse === null : reponse?.octets.equals(emis.octets)), 'interception HTTP incomplète')
      return emis
    })
  } finally {
    relais.closeAllConnections()
    await new Promise(resolve => relais.close(resolve))
  }
}
