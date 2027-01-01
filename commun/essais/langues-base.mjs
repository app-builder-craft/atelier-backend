import { demande, egal, test } from './preuves.mjs'

test('LG01 Le socle livré répond en français', async ({ api }) => {
  const appel = demande('GET', '/sessions')
  const historique = await api.refus({ ...appel, sansLangue: true }, 401, 'identification')
  const anglais = await api.refus({ ...appel, headers: { ...appel.headers, 'accept-language': 'en' } }, 401, 'identification')
  const francais = await api.refus({ ...appel, headers: { ...appel.headers, 'accept-language': 'fr' } }, 401, 'identification')
  egal(anglais.texte, historique.texte, 'anglais indisponible dans la base')
  egal(francais.headers.get('content-language'), 'fr', 'français déclaré')
  egal(francais.headers.get('vary')?.toLowerCase(), 'accept-language', 'variation du refus')
})
