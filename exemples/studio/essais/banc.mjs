import { execFile } from 'node:child_process'
import { promisify } from 'node:util'
import { readFileSync, writeFileSync } from 'node:fs'
import { dirname } from 'node:path'

const executer = promisify(execFile)
export const donnees = JSON.parse(readFileSync(new URL('../donnees.json', import.meta.url), 'utf8'))
export const etat = () => JSON.parse(readFileSync(process.env.STUDIO_ETAT, 'utf8'))

export async function commande(programme, args, options = {}) {
  try {
    return (await executer(programme, args, { timeout: 25000, killSignal: 'SIGKILL', ...options })).stdout
  } catch (e) {
    throw new Error(`PANNE DU BANC · ${programme} ${args[0]} · ${e.stderr?.trim() || e.code || e.message}`)
  }
}

export async function banc(...args) {
  const fichier = process.env.STUDIO_BANC
  const sortie = await commande(fichier, args, { cwd: dirname(fichier) })
  try {
    return sortie.trim() ? JSON.parse(sortie) : undefined
  } catch {
    throw new Error(`PANNE DU BANC · JSON invalide pour ${args[0]}`)
  }
}

export async function service(action, duree) {
  const description = await banc(action, ...(action === 'demarrer' ? ['--session', String(duree)] : []))
  if (description?.adresses?.length !== 2 ||
      !description.adresses.every(a => /^https?:\/\/[^?#]+[^/?#]$/.test(a)) ||
      !['reservations', 'traces'].every(cle => description.tables?.[cle] && description.lectures?.[cle])) {
    throw new Error('PANNE DU BANC · description du service incomplète')
  }
  for (const adresse of new Set(description.adresses)) {
    try {
      const reponse = await fetch(adresse + '/creneaux', { redirect: 'manual', signal: AbortSignal.timeout(3000) })
      await reponse.body?.cancel()
    } catch (e) {
      throw new Error(`PANNE DU BANC · ${adresse} ne répond pas · ${e.message}`)
    }
  }
  writeFileSync(process.env.STUDIO_ETAT, JSON.stringify({ ...description, duree }))
  return description
}
