import { readFileSync } from 'node:fs'

const texte = readFileSync(new URL('../attentes/ATTENTES.md', import.meta.url), 'utf8')
const identifiant = /^([A-Z]{1,3}[0-9]{2,})(?:\s|$)/
// Une règle compte où qu'elle soit écrite : une ligne de tableau qui commence par un identifiant.
// Dans la partie Exemples, toute autre ligne de tableau est une erreur, jamais un oubli silencieux.
let partie = ''
const lignes = texte.split('\n').flatMap(ligne => {
  partie = ligne.match(/^## +(.+?)\s*$/)?.[1] ?? partie
  const brute = ligne.trim()
  if (!brute.startsWith('|') && !(partie === 'Exemples' && brute.includes('|'))) return []
  const cellules = brute.replace(/^\||\|$/g, '').split('|').map(c => c.trim())
  const id = cellules[0].match(identifiant)?.[1]
  if (id && cellules.length > 1) return [{ id, aVenir: cellules.some(c => c.includes('**à venir**')) }]
  if (partie !== 'Exemples' || cellules[0] === 'ID' || cellules.every(c => /^:?-+:?$/.test(c))) return []
  throw new Error('ATTENTES.md · ligne d’exemple invalide · ' + brute)
})
export const ids = lignes.map(({ id }) => id)
export const aVenir = lignes.filter(ligne => ligne.aVenir).map(({ id }) => id)

// Les opérations ouvertes sont nommées, chacune avec son exemple : jamais un oubli.
export function ouvertes(titre) {
  const section = texte.split(new RegExp(`^## ${titre}\\s*$`, 'm'))[1]?.split(/^## /m)[0] ?? ''
  const lignes = section.trim().split('\n').filter(ligne => ligne.startsWith('- '))
  return lignes.map(ligne => {
    const entree = ligne.match(/^- `([A-Z]+ \/[^`]+)` \(([A-Z]{1,3}[0-9]{2,})(?:, \*\*à venir\*\*)?\)$/)
    if (!entree || !ids.includes(entree[2])) {
      throw new Error('ATTENTE MANQUÉE · ' + titre + ' · opération sans cas HTTP dans ATTENTES.md · ' + ligne)
    }
    return entree[1]
  }).sort()
}
