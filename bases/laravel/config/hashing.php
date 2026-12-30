<?php

return [
    'bcrypt' => [
        'rounds' => env('BCRYPT_ROUNDS', 12),
        'verify' => true,
        // Bcrypt ignore ce qui dépasse 72 octets : refuser à la création plutôt que couper en silence.
        'limit' => 72,
    ],
];
