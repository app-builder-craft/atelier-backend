import { spawn } from 'node:child_process'
import { once } from 'node:events'
import { mkdtemp, readFile, rm } from 'node:fs/promises'
import { fileURLToPath } from 'node:url'
import { resolve } from 'node:path'
import { parseArgs } from 'node:util'
import { banc, commande, donnees, service } from './banc.mjs'

const debut = performance.now()
const dossier = fileURLToPath(new URL('.', import.meta.url))
const travail = await mkdtemp('/tmp/studio-http-')
const rapport = travail + '/bilan.json'
let postgres, pile, processus, interruption
for (const signal of ['SIGINT', 'SIGTERM']) {
  process.once(signal, () => {
    interruption = signal
    if (processus?.pid && processus.exitCode === null && processus.signalCode === null) {
      try { process.kill(-processus.pid, signal) } catch (e) {
        if (e.code !== 'ESRCH') erreur(e.message)
      }
    }
  })
}

function erreur(message) {
  process.exitCode = 1
  console.error(message)
}

async function bilan(attendus) {
  const resultat = JSON.parse(await readFile(rapport, 'utf8'))
  const essais = []
  function lire(suite) {
    essais.push(...(suite.specs ?? []))
    suite.suites?.forEach(lire)
  }
  resultat.suites.forEach(lire)
  const declares = new Map()
  for (const spec of essais) {
    const id = spec.title.match(/^([A-Z]\d{2})\s/)?.[1]
    if (!attendus.includes(id)) erreur(`BILAN INVALIDE · essai inattendu · ${spec.title}`)
    declares.set(id, [...(declares.get(id) ?? []), ...spec.tests])
  }
  let joues = 0, reussis = 0
  for (const id of attendus) {
    const cas = declares.get(id) ?? []
    const essai = cas[0]
    const passage = essai?.results[0]
    let anomalie
    if (!essai) anomalie = 'absent'
    else if (cas.length !== 1) anomalie = 'en double'
    else if (essai.results.length > 1 || passage?.retry > 0) anomalie = 'rejoué'
    else if (essai.expectedStatus === 'skipped' || passage?.status === 'skipped') anomalie = 'sauté'
    else if (essai.expectedStatus !== 'passed' || !['passed', 'failed'].includes(passage?.status)) anomalie = 'interrompu ou marqué en échec'
    if (anomalie) {
      erreur(`BILAN INVALIDE · ${id} · ${anomalie}`)
      continue
    }
    const messages = passage.errors.map(e => e.message).filter(Boolean)
    if (messages.some(m => m.includes('PANNE DU BANC'))) {
      erreur(`${id} · ${messages.join('\n')}`)
      continue
    }
    joues++
    for (const a of passage.annotations ?? []) {
      if (a.type === 'verrous' && ['S01', 'S02', 'S05'].includes(id) || a.type === 'trace' && id === 'P04') {
        console.log(`${id} · ${a.description}`)
      }
    }
    if (passage.status === 'passed' && essai.status === 'expected') reussis++
    else erreur(`${id} · ${messages.some(m => m.includes('REFUS MANQUÉ')) ? 'REFUS MANQUÉ' : 'ATTENTE MANQUÉE'}\n${messages.join('\n')}`)
  }
  for (const e of resultat.errors) erreur(`PANNE DU BANC · ${e.message}`)
  console.log(`${joues}/${attendus.length} joués, ${reussis} réussis · T02 est interne à la pile (hors bilan HTTP).`)
}

try {
  const { values } = parseArgs({ options: { pile: { type: 'string' } } })
  if (!/^[a-z][a-z0-9-]*$/.test(values.pile ?? '')) throw new Error('Indiquer --pile <nom>.')
  const source = await readFile(new URL('../ATTENTES.md', import.meta.url), 'utf8')
  const lignes = [...source.matchAll(/^\|\s*([A-Z]\d{2})\s*\|([^\n]+)/gm)]
  const ids = lignes.map(ligne => ligne[1])
  if (ids.length < 2 || ids.length !== new Set(ids).size ||
      !lignes.some(([, id, suite]) => id === 'T02' && suite.includes('essai interne'))) {
    throw new Error('ATTENTES.md · liste vide, doublon ou T02 interne absent')
  }
  process.env.STUDIO_BANC = resolve(process.env.STUDIO_BANC ?? resolve(dossier, '..', values.pile, 'banc'))
  process.env.STUDIO_ETAT = travail + '/service.json'
  if (!process.env.PGHOST) {
    if (!/PostgreSQL\) 16\./.test(await commande('initdb', ['--version']))) {
      throw new Error('Placer les binaires PostgreSQL 16 dans le PATH')
    }
    const data = travail + '/data'
    Object.assign(process.env, { PGHOST: travail, PGPORT: '55432', PGUSER: 'studio', PGDATABASE: 'postgres' })
    await commande('initdb', ['-D', data, '-U', 'studio', '-E', 'UTF8', '--locale=C', '--auth-local=trust', '--auth-host=reject'])
    postgres = data
    await commande('pg_ctl', ['-D', data, '-l', travail + '/postgres.log', '-t', '15', '-w',
      '-o', `-k ${travail} -p ${process.env.PGPORT} -c listen_addresses=`, 'start'])
  }
  if (interruption) throw new Error(interruption)
  pile = true
  await service('demarrer', donnees.dureeSessionSecondes)
  if (interruption) throw new Error(interruption)
  processus = spawn(process.execPath, ['node_modules/@playwright/test/cli.js', 'test'], {
    cwd: dossier, detached: true, stdio: 'inherit',
    env: { ...process.env, PLAYWRIGHT_JSON_OUTPUT_FILE: rapport },
  })
  const [code] = await once(processus, 'exit')
  await bilan(ids.filter(id => id !== 'T02'))
  if (code !== 0) process.exitCode = 1
} catch (e) {
  erreur(e.message.startsWith('PANNE DU BANC') ? e.message : `PANNE DU BANC · ${e.message}`)
} finally {
  let arrete = true
  if (pile) await banc('arreter').catch(e => erreur(e.message))
  if (postgres) await commande('pg_ctl', ['-D', postgres, '-t', '15', '-m', 'fast', '-w', 'stop']).catch(e => {
    arrete = false
    erreur(e.message)
  })
  if (arrete) await rm(travail, { recursive: true, force: true })
  if (interruption) erreur(`Interrompu par ${interruption}`)
  console.log(`Durée totale ${((performance.now() - debut) / 1000).toFixed(2)} s`)
}
