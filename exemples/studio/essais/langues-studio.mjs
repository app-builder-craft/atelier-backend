import { mkdtemp, readFile, rm, writeFile } from 'node:fs/promises'
import { dirname, join } from 'node:path'
import { publier } from './publier-pages.mjs'
import { demande, egal, exige, test } from './preuves.mjs'

async function nora(api, agent = 'LuciolesAndroid/18') {
  const jeton = await api.entrer('nora')
  return (chemin, langue, etag) => {
    const appel = demande('GET', chemin, undefined, jeton)
    appel.headers['user-agent'] = agent
    if (chemin.startsWith('/pages/')) appel.headers.accept = 'application/a2ui+json, application/problem+json'
    if (langue !== undefined) appel.headers['accept-language'] = langue
    if (etag) appel.headers['if-none-match'] = etag
    return api.envoyer({ ...appel, sansLangue: true })
  }
}

function langueServie(reponse, langue, vary = ['accept-language']) {
  egal(reponse.headers.get('content-language'), langue, 'langue de la représentation')
  egal(reponse.headers.get('vary')?.toLowerCase().split(/,\s*/).sort(), [...vary].sort(), 'Vary complet')
}

test('LG02 Nora relit le même menu en français, en anglais puis en allemand', async ({ api }) => {
  const lire = await nora(api)
  const historique = await lire('/sessions')
  const avant = JSON.parse(historique.texte)
  for (const [demande, langue, titre] of [
    ['fr', 'fr', 'Annonce du studio'], ['EN-gb', 'en', 'Studio announcement'],
    ['fr;q=0.2, en;q=0.8', 'en', 'Studio announcement'], ['de', null, 'Annonce du studio'],
  ]) {
    const r = await lire('/sessions', demande)
    egal(r.statut, 200, 'statut du menu')
    const menu = JSON.parse(r.texte)
    egal(menu.menu.find(e => e.chemin === '/annonce')?.titre, titre, 'titre du menu')
    egal(menu.menu.map(({ titre, ...e }) => e), avant.menu.map(({ titre, ...e }) => e), 'chemins et droits stables')
    if (langue) langueServie(r, langue)
    else egal([r.texte, r.headers.get('vary'), r.headers.get('content-language')],
      [historique.texte, historique.headers.get('vary'), historique.headers.get('content-language')], 'menu historique')
  }
})
test('LG03 Nora reçoit un refus dans la langue du menu', async ({ api }) => {
  const lire = await nora(api)
  const historique = await lire('/pages/ardoise')
  for (const demande of ['fr', 'en', 'de']) {
    const r = await lire('/pages/ardoise', demande)
    const { type, title, status } = JSON.parse(r.texte)
    egal([r.statut, type, status], [404, 'urn:studio:introuvable', 404], 'même refus de page hors client')
    if (demande !== 'de') langueServie(r, demande)
    if (demande === 'en') exige(['Page not found', 'Resource not found'].includes(title), 'motif anglais')
    else egal(r.texte, historique.texte, 'refus historique octet pour octet')
  }
})

test('LG04 Nora ouvre la même page A2UI dans les deux langues', async ({ api }) => {
  const lire = await nora(api)
  for (const [langue, texte] of [['fr', 'Bienvenue au studio'], ['en', 'Welcome to the studio']]) {
    const r = await lire('/pages/annonce', langue)
    egal(r.statut, 200, 'page permise')
    langueServie(r, langue, ['accept', 'user-agent', 'accept-language'])
    exige(r.texte.includes(texte) && r.texte.includes('"surfaceId":"annonce"'), 'texte traduit et surface stable')
  }
})

test('LG05 Le même jeton a un ETag par langue, avec relecture conditionnelle', async ({ api }) => {
  const lire = await nora(api, 'curl/8.7.1')
  const fr = await lire('/sessions', 'fr')
  const etagFr = fr.headers.get('etag')
  const en = await lire('/sessions', 'en', etagFr)
  const etagEn = en.headers.get('etag')
  exige(etagFr && etagEn && etagFr !== etagEn, 'validateurs distincts')
  egal(en.statut, 200, '304 réservé à la langue du validateur')
  egal(en.texte, fr.texte, 'le validateur varie même si le menu est identique')
  for (const [langue, etag] of [['fr', etagFr], ['en', etagEn]]) {
    const r = await lire('/sessions', langue, etag)
    egal([r.statut, r.texte, r.headers.get('etag')], [304, '', etag], '304 vide dans la même langue')
    langueServie(r, null)
  }
  egal((await lire('/sessions', 'de')).headers.get('etag'), (await lire('/sessions')).headers.get('etag'), 'validateur historique')
})

test('LG06 Une page sans traduction ne remplace pas la page publiée', async ({ api }) => {
  const lire = await nora(api)
  const historique = await lire('/pages/annonce', 'en')
  const destination = process.env.PAGES_PUBLIEES
  const avant = await readFile(destination)
  const dossier = await mkdtemp(join(dirname(destination), 'langues-'))
  try {
    const source = JSON.parse(await readFile(new URL('../pages/candidat.json', import.meta.url)))
    source['annonce-18'].messages[1].updateComponents.components[0].text = 'Texte sans traduction'
    const candidat = join(dossier, 'candidat.json')
    await writeFile(candidat, JSON.stringify(source))
    // Le témoin à venir ne doit pas modifier la publication du reste de la suite.
    const copie = join(dossier, 'publie.json')
    await writeFile(copie, avant)
    let refus
    try { await publier(candidat, copie, new URL('../pages/politique.json', import.meta.url)) } catch (erreur) { refus = erreur }
    exige(/Traduction manquante/.test(refus?.message), 'le texte non traduit est refusé')
    egal(await readFile(copie), avant, 'la publication reste identique')
    egal((await lire('/pages/annonce', 'en')).texte, historique.texte, 'dernière version toujours lisible')
  } finally {
    await rm(dossier, { recursive: true, force: true })
  }
})
