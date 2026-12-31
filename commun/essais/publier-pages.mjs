import { readFile, rename, rm, writeFile } from 'node:fs/promises'
import { randomUUID } from 'node:crypto'
import { budgetPage, verifierPage } from './pages-a2ui.mjs'

const lire = async fichier => JSON.parse(await readFile(fichier, 'utf8'))

export async function publier(candidat, destination, politique) {
  const regles = await lire(politique)
  const texte = await readFile(candidat, 'utf8')
  if (Buffer.byteLength(texte) > 8 * budgetPage) throw new Error('Publication trop volumineuse')
  const variantes = JSON.parse(texte)
  if (Object.keys(regles).some(nom => !Object.hasOwn(variantes, nom))) throw new Error('Variante perdue')
  const selections = new Set()
  for (const [nom, { surface, messages }] of Object.entries(variantes)) {
    if (!Object.hasOwn(regles, nom) || regles[nom].surface !== surface) throw new Error('Variante inconnue')
    const { client, depuis, droit, actions } = regles[nom]
    if (typeof client !== 'string' || !client || !Number.isInteger(depuis) || depuis < 1 ||
      depuis > 2147483647 || typeof droit !== 'boolean') throw new Error('Sélection de variante invalide')
    const selection = JSON.stringify([client, surface, depuis, droit])
    if (selections.has(selection)) throw new Error('Deux variantes pour la même sélection')
    selections.add(selection)
    verifierPage(messages, surface, actions)
    variantes[nom] = { surface, client, depuis, droit, messages }
    const valeurs = messages[2]?.updateDataModel?.value ?? {}
    if (Object.keys(valeurs).sort().join(',') !== regles[nom].valeurs.slice().sort().join(',') ||
      Object.values(valeurs).some(v => v !== '')) throw new Error('Emplacements de données invalides')
  }
  const precedente = await lire(destination).catch(erreur => {
    if (erreur.code !== 'ENOENT') throw erreur
  })
  for (const [nom, variante] of Object.entries(precedente ?? {})) {
    if (variantes[nom]?.surface !== variante.surface ||
      ['client', 'depuis', 'droit'].some(cle => Object.hasOwn(variante, cle) && variantes[nom][cle] !== variante[cle])) {
      throw new Error(`Variante perdue (${nom})`)
    }
  }
  const temporaire = destination + '.' + randomUUID()
  try {
    await writeFile(temporaire, JSON.stringify(variantes), { flag: 'wx' })
    await rename(temporaire, destination)
  } finally {
    await rm(temporaire, { force: true })
  }
}

if (import.meta.main) {
  try {
    if (process.argv.length !== 5) throw new Error('Usage : node publier-pages.mjs candidat.json publication.json politique.json')
    await publier(...process.argv.slice(2))
  } catch (erreur) {
    console.error(erreur.message)
    process.exitCode = 1
  }
}
