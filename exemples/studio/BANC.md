# Banc commun Laravel et Huma

Les essais démarrent une base PostgreSQL 16 jetable, puis pilotent la pile par un seul fichier exécutable, `banc`, à la racine du service (`exemples/studio/<pile>/banc`). À côté, `contrat.json` est la description OpenAPI exportée par l’outil de la pile, sans retouche. Chaque réponse doit respecter ce contrat et le contrat prévu. Rien d’autre n’est commun.

## Commandes de la pile

Chaque commande lit la base dans `PGHOST` (dossier du socket), `PGPORT`, `PGUSER` et `PGDATABASE`, écrit au plus un objet JSON sur la sortie standard, et finit par le code 0 ou un message clair sur la sortie d’erreur.

| Commande | Effet | Sortie |
|---|---|---|
| `banc demarrer --session <secondes>` | Crée le schéma s’il manque, démarre le service avec cette durée de session et rend la main quand il répond. | `{"adresses":["http://127.0.0.1:…","http://127.0.0.1:…"],"tables":{"reservations":"…","traces":"…"},"lectures":{"reservations":"SELECT …","traces":"SELECT …"}}` |
| `banc preparer [--proche]` | Vide la base et pose les données de `donnees.json` : aucune session, réservation ni trace, aucun compteur d’échecs de connexion. Avec `--proche`, `nord-proche` et `sud-proche` débutent après `debutProcheMinutes`. | `{"instant":"…Z","debuts":{"nord-proche":"…Z", …}}` |
| `banc profil <identifiant> <profil>` | Change le profil d’une personne sans toucher à ses sessions. | aucune |
| `banc redemarrer` | Arrête puis relance le service, même base et mêmes réglages, sans rien vider. | comme `demarrer` |
| `banc arreter` | Arrête tout ce que la pile a lancé, même après un échec. | aucune |

- Les deux adresses servent le même service et peuvent être égales si un seul processus traite plusieurs demandes à la fois. Le chemin des opérations suit directement l’adresse : `<adresse>/creneaux`.
- `lectures.reservations` rend les colonnes `id`, `client`, `creneau`, `personne`, `date`. `lectures.traces` y ajoute `reservation`, l’`id` de la réservation liée. `client`, `creneau` et `personne` sont ceux de `donnees.json`. Les essais exécutent eux-mêmes ces requêtes.
- `banc` ne contient aucune règle du service et n’ouvre aucune porte dans le service : ni horloge fictive, ni panne simulée, ni opération réservée aux essais.

## Horloge réelle et transport

Démarrer le service avant de préparer les décalages. Pour A03, A06 et A09, démarrer avec la durée de deux secondes, obtenir le jeton, puis attendre au moins la durée configurée après sa réception. Pour T03 à T05, préparer le créneau concerné avec le décalage court des données et utiliser son heure enregistrée. Exécuter R06 avant le début pour T03 et T04. Attendre jusqu’après la borne, avec un délai maximal de banc. Si la préparation a déjà dépassé le début, la précondition a échoué. Pour T02, l’essai interne appelle la règle avec un début exactement égal à son instant de comparaison, sans horloge fictive dans le service. En S03 et P01, le banc intercepte la réponse du service et la jette avant livraison au client, après avoir vérifié la réponse émise.

## Simultanéité en S01, S02 et S05

Dans une connexion de contrôle, ouvrir une transaction et prendre un verrou PostgreSQL `SHARE` sur la table des réservations. Envoyer les appels sur deux connexions HTTP indépendantes, le second quand le premier attend déjà. Depuis une autre connexion PostgreSQL, attendre que deux processus distincts du service soient en attente d’un verrou et que `pg_blocking_pids` les relie au verrou de contrôle, directement ou l’un derrière l’autre. Un service qui verrouille d’abord la ligne du créneau est donc admis. En S05, changer alors le profil de la seconde personne avec `banc profil`. Relâcher le verrou, collecter les deux réponses et vérifier les effets en base. Borner l’attente et libérer le verrou même en cas d’échec. Sans preuve des deux attentes, l’essai ne démontre pas la simultanéité.

## Échec de la trace en P04

Dans la base isolée, poser une contrainte `CHECK (false) NOT VALID` sur la table des traces et valider la transaction avant l’appel. Jouer P04, confirmer que la contrainte a refusé l’insertion de la trace, puis contrôler le 500 et l’absence de réservation et de trace. Retirer la contrainte, y compris en cas d’échec. Jouer P05 et P06 après retrait.
