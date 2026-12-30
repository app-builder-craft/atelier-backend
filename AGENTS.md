# Construire un service

Un service construit ici est un projet ordinaire de sa pile. Aucun générateur, aucune couche cachée. Ce guide dit seulement ce qu'une IA oublie ou croit à tort, et comment le prouver. Pour le reste, suis les aides officielles de la version installée.

## Partir de la base

| Pile | Base à copier | Ce qui trompe |
|---|---|---|
| Laravel | [`bases/laravel`](./bases/laravel/README.md) | [profil](./profils/laravel.md) |
| Go | [`bases/go`](./bases/go/README.md) | [profil](./profils/go.md) |
| ASP.NET | [`bases/aspnet`](./bases/aspnet/README.md) | [profil](./profils/aspnet.md) |
| Rust avec Axum | [`bases/axum`](./bases/axum/README.md) | [profil](./profils/axum.md) |

Une base est un projet complet et sans métier : connexion, sessions, droits, menu, refus, corps fermé, contrat publié, banc d'essai et commande de contrôle. Copie-la, puis écris **seulement le métier**, aux endroits que son README indique. [`exemples/studio`](./exemples/studio/README.md) montre un métier complet posé sur chacune.

- Écris dans le README du service la pile et la révision copiée : `git log -1 --format=%h -- bases/<pile>`. C'est ainsi qu'une correction de la base retrouvera les services concernés.
- Tu dois changer un fichier commun pour écrire ton métier ? C'est un manque de la base : signale-le, et corrige-le aussi dans l'atelier.

## Avant le code

1. La demande tient en une phrase du propriétaire. Écris-en les **attentes** : une ligne par exemple, avec un identifiant stable, l'acteur, son client, l'état initial, l'appel exact, la réponse et ce qui change en base. Autant de lignes interdites que permises.
2. Fais relire et geler les attentes et le contrat OpenAPI prévu. Une erreur de droit écrite ici passerait ensuite tous les essais.
3. Celui qui écrit les essais ne lit pas le service. Celui qui écrit le service ne lit pas les essais. Une attente ambiguë se corrige dans les attentes, jamais en silence d'un seul côté.

## Règles du service

- **Fermé par défaut.** Toute opération exige une session, sauf celles que les attentes disent publiques. Mais sans droit déclaré, elle est ouverte à **toute** session : chaque action a donc, dans les attentes, une ligne où une personne connectée sans ce droit est refusée. Recoupe les routes réelles, l'export et les attentes : aucune route en trop.
- **Trois questions distinctes, dans cet ordre.** Qui est-ce (401) ? A-t-il le droit de cette action (403) ? Cette cible est-elle à son client (404, comme si elle n'existait pas) ? Voir une liste ne donne pas le droit d'agir dessus.
- **La personne et le client viennent de la session**, jamais de la demande : ni du corps, ni de l'adresse, ni d'un en-tête. Un relais ou une passerelle placés devant peuvent filtrer des en-têtes ; le service reste sûr sans eux. Filtre aussi les listes. Relis le droit à chaque appel : une session ouverte ne garde pas un droit retiré.
- **Corps fermé.** Un champ inconnu est refusé (422), à tous les niveaux.
- **Réponse explicite.** Énumère les champs de sortie. Ne renvoie jamais un enregistrement entier.
- **Refus au standard RFC 9457** (`application/problem+json`), avec un `type` stable que l'écran peut traduire. Aucun détail interne : requête SQL, chemin de fichier, trace.
- **La base garantit l'unicité**, pas un contrôle fait avant l'écriture. Écritures liées dans une seule transaction. Lis l'heure, l'état et le droit qui décident **après** avoir obtenu le verrou.
- **Une reprise après réponse perdue** retrouve le premier résultat, sans seconde écriture.
- **La connexion est limitée**, les sessions expirent et se révoquent.
- Menu, chemins et actions permises viennent du service. Les cacher à l'écran ne protège rien.

## Preuves

- Les essais du contrat appellent le vrai serveur par HTTP, avec la vraie base. Les essais internes de la pile les complètent, ils ne les remplacent pas.
- Une écriture refusée se prouve en relisant la base, pas avec le seul statut.
- Deux appels lancés ensemble ne prouvent pas la concurrence. Montre qu'ils se chevauchaient au moment critique, par exemple que les deux attendaient, l'un derrière l'autre ou derrière le même verrou.
- Un serveur qui ne démarre pas n'est jamais une faute détectée ni un refus réussi.
- Toutes les attentes gelées sont jouées, une fois chacune, sans reprise ni omission.

## Contrat

L'outil natif de la pile exporte l'OpenAPI depuis le code. Compare-le au contrat prévu, lis chaque écart, corrige à la source. Ne retouche jamais le fichier exporté. Il décrit la **forme** des réponses, pas les valeurs du jour : une liste d'une seule entrée reste une liste, sinon l'écran casse à la deuxième. Une fois accepté, c'est lui qui fait foi pour l'écran.

## Remise

Révision, versions, commandes, attentes jouées et réussies, écarts du contrat, durée totale, et ce qui n'est pas prouvé. Écris « non vérifié » quand c'est le cas.
