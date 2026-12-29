# Banc commun Laravel et Huma

Chaque pile fournit un fichier d’adaptation pour démarrer le service avec la durée de session choisie, l’arrêter, obtenir son adresse et préparer une base PostgreSQL d’essai isolée à partir de `donnees.json`. Le redémarrage de P07 conserve la base et la configuration qui rendent les jetons valides. La préparation repart d’une base neuve : aucune session, réservation ni trace, aucun compteur d’échecs de connexion. Elle retourne l’instant UTC de référence et les débuts effectivement enregistrés. Le fichier indique comment changer le profil d’une personne sans rouvrir sa session, comme dans R10.

Le banc doit pouvoir compter réservations et traces dans les deux clients, filtrer par client, créneau et personne, et relever les identités, dates et liens entre enregistrements pour comparer l’avant et l’après. Il doit aussi observer les effets sur les sessions par les appels du tableau. L’adaptation fournit au banc les moyens de prendre le verrou et de poser la contrainte décrits ci-dessous.

## Horloge réelle et transport

Démarrer le service avant de préparer les décalages. Pour A03, A06 et A09, démarrer avec la durée de deux secondes, obtenir le jeton, puis attendre au moins la durée configurée après sa réception. Pour T03 à T05, préparer le créneau concerné avec le décalage court des données et utiliser son heure enregistrée. Exécuter R06 avant le début pour T03 et T04. Attendre jusqu’après la borne, avec un délai maximal de banc. Si la préparation a déjà dépassé le début, la précondition a échoué. Pour T02, l’essai interne appelle la règle avec un début exactement égal à son instant de comparaison, sans horloge fictive dans le service. En S03 et P01, le banc intercepte la réponse du service et la jette avant livraison au client, après avoir vérifié la réponse émise.

## Simultanéité en S01 et S02

Dans une connexion de contrôle, ouvrir une transaction et prendre un verrou PostgreSQL `SHARE` sur la table des réservations. Envoyer les appels sur deux connexions HTTP indépendantes. Depuis une autre connexion PostgreSQL, attendre que deux processus distincts du service soient en attente d’un verrou et que `pg_blocking_pids` les relie au verrou de contrôle, directement ou l’un derrière l’autre. Un service qui verrouille d’abord la ligne du créneau est donc admis. Relâcher le verrou, collecter les deux réponses et vérifier les effets en base. Borner l’attente et libérer le verrou même en cas d’échec. Sans preuve des deux attentes, l’essai ne démontre pas la simultanéité.

## Échec de la trace en P04

Dans la base isolée, poser une contrainte `CHECK (false) NOT VALID` sur la table des traces et valider la transaction avant l’appel. Jouer P04, confirmer que la contrainte a refusé l’insertion de la trace, puis contrôler le 500 et l’absence de réservation et de trace. Retirer la contrainte, y compris en cas d’échec. Jouer P05 et P06 après retrait.
