import { readFileSync } from 'node:fs'

const texte = readFileSync(new URL('../attentes/ATTENTES.md', import.meta.url), 'utf8')
const exemples = texte.split(/^## Exemples\s*$/m)[1]?.split(/^## /m)[0] ?? ''
const lignes = exemples.split('\n').flatMap(ligne => {
  const texte = ligne.trim()
  if (!texte.includes('|')) return []
  const cellules = texte.replace(/^\||\|$/g, '').split('|').map(c => c.trim())
  const [id] = cellules
  if (cellules.length > 1 && (id === 'ID' || cellules.every(c => /^:?-+:?$/.test(c)))) return []
  if (!/^[A-Z][0-9]{2,}$/.test(id) || cellules.length < 2) {
    throw new Error('ATTENTES.md · ligne d’exemple invalide · ' + texte)
  }
  return [{ id, aVenir: cellules.some(c => c.includes('**à venir**')) }]
})
export const ids = lignes.map(({ id }) => id)
export const aVenir = lignes.filter(ligne => ligne.aVenir).map(({ id }) => id)

// Les opérations ouvertes sont nommées, chacune avec son exemple : jamais un oubli.
export function ouvertes(titre) {
  const section = texte.split(new RegExp(`^## ${titre}\\s*$`, 'm'))[1]?.split(/^## /m)[0] ?? ''
  const lignes = section.trim().split('\n').filter(ligne => ligne.startsWith('- '))
  return lignes.map(ligne => {
    const entree = ligne.match(/^- `([A-Z]+ \/[^`]+)` \(([A-Z][0-9]{2,})\)$/)
    if (!entree || !ids.includes(entree[2])) {
      throw new Error('ATTENTE MANQUÉE · ' + titre + ' · opération sans cas HTTP dans ATTENTES.md · ' + ligne)
    }
    return entree[1]
  }).sort()
}
