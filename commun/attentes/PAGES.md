# Pages facultatives

Le contrat prévu décide des opérations à éprouver. L’essai d’une opération absente indique « sans objet ». Chaque opération accepte toute session valide et résout ensuite la page dans le client de la personne. Le menu garde les chemins natifs, puis annonce uniquement les pages permises pour la version. Le geste suit le message Action officiel A2UI et reprend le droit et les validations de l’opération métier. Une personne privée du droit d’agir ne reçoit ni le champ, ni sa valeur, ni le bouton.

## Opérations ouvertes à toute session

- `GET /pages/{page}` (PG01)
- `POST /pages/{page}/actions` (PG07)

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
| PG11 <!-- contrat: GET /pages/{page} --> | Garder la variante de la 17. La 19 reçoit le même menu et les mêmes pages que la 18. Une version trop ancienne ou illisible n’ajoute aucun chemin au menu et reçoit 406. | Aucun |
| PG12 <!-- contrat: GET /pages/{page} --> | Rejeter une publication invalide et servir encore la dernière bonne par HTTP. | Aucun |
| PG13 <!-- contrat: POST /pages/{page}/actions --> | Refuser la session révoquée, le média incompatible et le client étranger avant l’écriture. | Aucun |
| PG14 <!-- contrat: POST /pages/{page}/actions --> | Accepter un corps de geste jusqu’à 16 Kio et refuser le premier octet de trop. | Une réservation pour le seul geste admis |
