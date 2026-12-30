<?php

return [
    'nom' => 'Studio des lucioles',
    'serveurs' => ['Démo' => 'https://studio-lucioles.example'],
    'description' => 'Créneaux de 30 minutes, affichés en UTC. Les corps de requête sont fermés.',
    'prefixe_refus' => 'urn:studio:',
    'schema_bearer' => 'JetonStudio',
    'refus' => [
        'introuvable' => [404, 'Créneau introuvable'],
        'occupe' => [409, 'Créneau occupé'],
        'commence' => [409, 'Créneau commencé'],
    ],
    'menu' => [
        ['titre' => 'Studio', 'chemin' => '/studio', 'actions' => ['reserver']],
    ],
    'preuves' => [
        'tables' => ['reservations' => 'reservations', 'traces' => 'traces'],
        'lectures' => [
            'reservations' => 'SELECT r.id, r.client, c.creneau, u.identifiant AS personne, r.date FROM reservations r JOIN creneaux c ON c.id = r.creneau_id JOIN users u ON u.id = r.user_id',
            'traces' => 'SELECT t.id, t.client, c.creneau, u.identifiant AS personne, t.date, t.reservation_id AS reservation FROM traces t JOIN creneaux c ON c.id = t.creneau_id JOIN users u ON u.id = t.user_id',
        ],
    ],
    'options_preparation' => ['proche'],
];
