<?php

namespace App\Http\Controllers;

use App\Http\Resources\CreneauResource;
use App\Models\Creneau;
use App\Models\User;
use Illuminate\Http\Request;
use Illuminate\Http\Resources\Json\AnonymousResourceCollection;

class CreneauController extends Controller
{
    /** Liste les créneaux strictement futurs du client de la session. */
    public function index(Request $request): AnonymousResourceCollection
    {
        /** @var User $user */
        $user = $request->user();

        return CreneauResource::collection(Creneau::query()
            ->where('client', $user->client)
            ->where('debut', '>', now()->format('Y-m-d H:i:s.uP'))
            ->with('reservation')
            ->orderBy('debut')
            ->orderBy('creneau')
            ->get());
    }
}
