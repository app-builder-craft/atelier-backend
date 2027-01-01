# Pages facultatives

Le contrat prévu décide des opérations à éprouver. L’essai d’une opération absente indique « sans objet ». Chaque opération accepte toute session valide et résout ensuite la page dans le client de la personne. Le menu garde les chemins natifs, puis annonce uniquement les pages permises pour la version. Le geste suit le message Action officiel A2UI et reprend le droit et les validations de l’opération métier. Une personne privée du droit d’agir ne reçoit ni le champ, ni sa valeur, ni le bouton.

## Opérations ouvertes à toute session

- `GET /pages/{page}` (PG01)
- `POST /pages/{page}/actions` (PG07)
- `GET /pages/images/{image}` (PG15)

## Exemples

| ID | Attente | Effet en base |
| --- | --- | --- |
| PG01 <!-- contrat: GET /pages/{page} --> | Lire une annonce permise, au média et au catalogue acceptés. | Aucun |
| PG02 <!-- contrat: GET /pages/{page} --> | Refuser une page interdite et les données privées. | Aucun |
| PG03 <!-- contrat: GET /pages/{page} --> | Même 404 pour page inconnue et page d’un autre client. | Aucun |
| PG04 <!-- contrat: GET /pages/{page} --> | Un jeton révoqué reçoit 401 avant la négociation du format. | Aucun |
| PG05 <!-- contrat: GET /pages/{page} --> | Refuser un média exclu, même avec un joker permis. | Aucun |
| PG06 <!-- contrat: POST /pages/{page}/actions --> | Après retrait du droit, cacher le champ, sa valeur et le bouton et refuser le geste vu avant le retrait. | Aucun |
| PG07 <!-- contrat: POST /pages/{page}/actions --> | Le geste réussi rend la page à jour. Reprendre ce geste de réservation ne réécrit pas. | Une réservation et sa trace |
| PG08 <!-- contrat: POST /pages/{page}/actions --> | Le rejet d’un champ fournit son pointeur JSON dans errors. | Aucun |
| PG09 <!-- contrat: POST /pages/{page}/actions --> | Refuser un geste inconnu ou venu d’une autre surface. | Aucun |
| PG10 <!-- contrat: POST /pages/{page}/actions --> | Refuser les propriétés supplémentaires. | Aucun |
| PG11 <!-- contrat: GET /pages/{page} --> | Garder la variante de la 17. La 19 reçoit le même menu et les mêmes pages que la 18. La 19 annonce `example.studio.mobile/19`. Un navigateur, curl et une version trop ancienne ou illisible gardent le menu natif et reçoivent 406 pour les pages. | Aucun |
| PG12 <!-- contrat: GET /pages/{page} --> | Rejeter une publication invalide et servir encore la dernière bonne par HTTP. | Aucun |
| PG13 <!-- contrat: POST /pages/{page}/actions --> | Refuser la session révoquée, le média incompatible et le client étranger avant l’écriture. | Aucun |
| PG14 <!-- contrat: POST /pages/{page}/actions --> | Accepter un corps de geste jusqu’à 16 Kio et refuser le premier octet de trop. | Une réservation pour le seul geste admis |
| PG15 <!-- contrat: GET /pages/images/{image} --> | Servir le PNG de la variante illustrée au client permis, refuser le jeton absent et cacher l’image aux autres clients et anciennes versions. | Aucun |

### Publier un écran Basic

Un écran A2UI peut montrer du texte, une icône du catalogue, une image avec son
texte de remplacement, des cartes, des lignes, des colonnes, une liste, des
onglets et une fenêtre d’aide. Il peut proposer un bouton, un champ, une case, un
menu de choix, une date, une heure et un curseur. Les contrôles `required`,
`length`, `numeric` et `email` aident la personne. Le service vérifie toujours
la saisie et le droit au moment du geste.

Donne à chaque variante un `titre` destiné au menu. Publie ensemble les
variantes, leurs titres et leurs images avec `essais/publier-pages.mjs`. Dans
la politique, déclare les données statiques dans `donnees` et les emplacements
que remplit le service dans `valeurs`.
Place les PNG dans `images/` auprès de la politique. Dans le document, écris
`/pages/images/nom.png` et la description. Le service sert ce chemin avec
le même jeton que la page, après avoir vérifié que l’image figure dans une
variante accessible. Le téléphone refuse les redirections. Une image fait au
plus 256 Kio, 2 048 pixels par côté et 2 097 152 pixels en tout.

Pour une liste, `children: {"componentId":"ligne","path":"/lignes"}` répète
une vue par objet. Dans la vue, `{"path":"nom"}` lit le nom de la ligne. Le
service peut fournir une liste d’actions vide pour une ligne sans droit. Le
geste contient le nom du bouton du gabarit et l’identifiant de la ligne.
Compte au plus 24 objets par gabarit et 128 vues en tout après expansion.
Garde en natif les longues listes, les mots de passe, la vidéo et le son.
Les regex, les SVG libres et les fonctions générales restent hors profil.

À la publication, Ajv applique le [schéma Basic officiel épinglé](../essais/a2ui-v0.9/Source.md).
La [politique de publication](../essais/pages-a2ui.mjs) contrôle les effets et les budgets de rendu.
Déclare les chemins utilisables par `openUrl` dans le tableau `menu` de la variante.
Les options, les dates et les contrôles de saisie suivent le catalogue officiel.
Les anciennes variantes déjà publiées gardent leur sélection.
