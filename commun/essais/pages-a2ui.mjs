import { readFileSync } from 'node:fs'
import Ajv2020 from 'ajv/dist/2020.js'
import addFormats from 'ajv-formats'

const origine = 'https://a2ui.org/specification/v0_9/'
const schema = nom => JSON.parse(readFileSync(new URL(`a2ui-v0.9/${nom}.json`, import.meta.url)))
const ajv = addFormats(new Ajv2020({ strict: false }))
const catalogue = schema('catalog')
ajv.addSchema(catalogue, origine + 'catalog.json')
for (const nom of ['common_types', 'server_to_client', 'server_to_client_list']) ajv.addSchema(schema(nom))
const liste = ajv.getSchema(origine + 'server_to_client_list.json')
const action = ajv.compile(schema('client_to_server'))

function exiger(valide, message) {
  if (!valide) throw new Error(message)
}

export const mediaPage = 'application/a2ui+json'
export const catalogueBasic = catalogue.$id
export const budgetPage = 16 * 1024

export function verifierGeste(corps) {
  exiger(action(corps) && corps.action, 'Message d’action A2UI attendu')
}

// Sous-ensemble fini pour les pages sans ressources ni calcul. Le schéma
// officiel valide d'abord les formes. Ce contrôle borne les effets permis.
export function verifierPage(messages, surface, actions) {
  exiger(Buffer.byteLength(JSON.stringify(messages)) <= budgetPage, 'Page trop volumineuse')
  exiger(liste(messages), ajv.errorsText(liste.errors))
  const [ouverture, dessin, donnees] = messages
  const creation = ouverture?.createSurface
  const composants = dessin?.updateComponents?.components
  exiger(messages.length >= 2 && messages.length <= 3 && creation?.catalogId === catalogueBasic &&
    !creation.sendDataModel && !creation.theme && creation.surfaceId === surface &&
    dessin?.updateComponents?.surfaceId === surface && composants?.length <= 32, 'Surface Basic attendue')
  const valeurs = donnees?.updateDataModel
  exiger(!donnees || (valeurs?.surfaceId === surface && valeurs.path === '/' &&
    valeurs.value && !Array.isArray(valeurs.value) && typeof valeurs.value === 'object' &&
    Object.values(valeurs.value).every(v => typeof v === 'string')), 'Valeurs locales simples attendues')
  const parId = new Map(composants.map(c => [c.id, c]))
  exiger(parId.size === composants.length, 'Identifiant de composant en double')
  const visites = new Set()
  const utilisees = new Set()
  const evenements = new Set()
  function liaison(v) {
    if (typeof v === 'string') {
      exiger(!/[<>\[\]]|(?:https?|mailto):/i.test(v), 'Texte avec adresse ou balisage')
      return
    }
    const champ = v?.path?.slice(1)
    exiger(v?.path === '/' + champ && /^[a-z][a-z0-9-]*$/.test(champ) &&
      Object.hasOwn(valeurs?.value ?? {}, champ), 'Liaison locale inconnue')
    utilisees.add(champ)
  }
  function visiter(id, profondeur) {
    const c = parId.get(id)
    exiger(c && !visites.has(id) && profondeur <= 8, 'Arbre de composants invalide')
    visites.add(id)
    exiger(!c.checks, 'Calcul non autorisé')
    switch (c.component) {
      case 'Text': liaison(c.text); break
      case 'TextField': liaison(c.label); liaison(c.value); break
      case 'Column':
        exiger(Array.isArray(c.children), 'Gabarit non autorisé')
        for (const enfant of c.children) visiter(enfant, profondeur + 1)
        break
      case 'Button': {
        visiter(c.child, profondeur + 1)
        const evenement = c.action.event
        const autorisation = actions[evenement?.name]
        const champs = autorisation?.champs
        const contexte = evenement?.context ?? {}
        exiger(!c.action.functionCall && autorisation?.source === id && !evenements.has(evenement?.name) && Array.isArray(champs) &&
          Object.keys(contexte).length === champs.length && champs.every(champ =>
            contexte[champ]?.path === '/' + champ), 'Action indisponible sur cette page')
        evenements.add(evenement.name)
        champs.forEach(champ => liaison(contexte[champ]))
        break
      }
      default: throw new Error('Composant non autorisé')
    }
  }
  visiter('root', 1)
  exiger(evenements.size === Object.keys(actions).length, 'Action annoncée absente')
  exiger(visites.size === parId.size, 'Composant inaccessible')
  exiger(utilisees.size === Object.keys(valeurs?.value ?? {}).length, 'Valeur inutilisée')
}
