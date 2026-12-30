import { readFileSync } from 'node:fs'

const texte = readFileSync(new URL('../attentes/ATTENTES.md', import.meta.url), 'utf8')
const exemples = texte.split(/^## Exemples\s*$/m)[1]?.split(/^## /m)[0] ?? ''
const lignes = [...exemples.matchAll(/^\|\s*([^|\n]+?)\s*\|([^\n]+)/gm)]
  .filter(([, id]) => id !== 'ID' && !/^:?-+:?$/.test(id))
export const ids = lignes.map(([, id]) => id)
if (ids.some(id => !/^[A-Z][0-9]{2,}$/.test(id))) {
  throw new Error('ATTENTES.md · identifiant invalide dans les exemples')
}
const marque = texte => lignes.filter(([, , suite]) => suite.includes(texte)).map(([, id]) => id)
// Une règle écrite avant le service : annoncée, jouée, mais pas encore exigée.
export const aVenir = marque('**à venir**')
export const internes = marque('essai interne de chaque pile')

// Les opérations ouvertes sont nommées, chacune avec son exemple : jamais un oubli.
export function ouvertes(titre) {
  const section = texte.split(new RegExp(`^## ${titre}\\s*$`, 'm'))[1]?.split(/^## /m)[0] ?? ''
  const lignes = section.trim().split('\n').filter(ligne => ligne.startsWith('- '))
  return lignes.map(ligne => {
    const entree = ligne.match(/^- `([A-Z]+ \/[^`]+)` \(([A-Z][0-9]{2,})\)$/)
    if (!entree || !ids.includes(entree[2]) || internes.includes(entree[2])) {
      throw new Error('ATTENTE MANQUÉE · ' + titre + ' · opération sans cas HTTP dans ATTENTES.md · ' + ligne)
    }
    return entree[1]
  }).sort()
}
