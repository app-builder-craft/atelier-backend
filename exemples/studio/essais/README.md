# Essais HTTP du Studio des lucioles

Avec Node 26.15.1 et Bun 1.4.4, depuis ce dossier.

```sh
bun install --frozen-lockfile --ignore-scripts
bun run test --pile laravel
```

La commande appelle `../laravel/banc` selon [BANC.md](../BANC.md). Pour une autre pile, donner le nom de son dossier voisin à `--pile`. `STUDIO_BANC` permet de donner le chemin absolu d’un banc externe, par exemple celui du témoin. Le relais HTTP qui jette les réponses dans les scénarios qui partent d’une réponse perdue écoute sur le port 8129, réglable par `STUDIO_PORT_RELAIS`.

Sans `PGHOST`, mettre les binaires PostgreSQL 16 dans le `PATH` sur macOS ou Ubuntu. Le lanceur initialise un cluster temporaire sur socket Unix et le retire après les essais. Ce chemin de démarrage reste à essayer sur les deux systèmes. Avec `PGHOST`, fournir aussi `PGPORT`, `PGUSER` et `PGDATABASE` pour une **base réservée à ces essais**. Le banc efface et prépare ses données pour chaque cas. Le rôle PostgreSQL doit pouvoir poser le verrou et la contrainte prévus dans BANC.md, ainsi que le déclencheur et la séquence qui attestent la tentative de trace en P04.

Les titres reprennent les identifiants d’[ATTENTES.md](../ATTENTES.md). Le lanceur relit la liste, fait passer chaque essai une fois et compte les échecs de transport ou de préparation comme pannes du banc. T02 est interne à chaque pile et exclu du bilan HTTP. Le bilan affiche la durée totale et les deux PID PostgreSQL observés pour chacune des courses S01, S02 et S05.

Les réponses JSON sont validées avec les schémas du contrat prévu et comparées aux valeurs des exemples. `yaml` sert à lire le contrat gelé directement sous Node, et `ajv-formats` à valider son format `date-time`. Les lectures PostgreSQL viennent du banc de la pile. Elles servent à vérifier les réservations et les traces dans les deux clients. La création, la révocation et l’expiration des sessions sont observées par HTTP.
