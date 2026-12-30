# Studio des lucioles

Service fictif : « Mon équipe veut réserver un créneau de studio. »

- [`ATTENTES.md`](./ATTENTES.md) : ce que le service permet et refuse. Gelé avant le code.
- [`contrat-prevu.yaml`](./contrat-prevu.yaml) : description OpenAPI prévue, avant celle qu'exporte chaque pile.
- [`donnees.json`](./donnees.json) : données fictives de départ.
- [`assembler.sh`](./assembler.sh) : crée le service complet, la base de la pile puis les fichiers de ce métier.
- [`BANC.md`](./BANC.md) : ce que les essais demandent à chaque pile.

Chaque dossier de pile ne contient que le métier. Le reste vient de [`bases/`](../../bases). Les mêmes essais jugent toutes les piles. Changer une attente se fait dans une PR à part, jamais avec un service.
