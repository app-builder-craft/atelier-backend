<?php

namespace Tests\Feature;

use Illuminate\Support\Facades\Route;
use Tests\TestCase;

class ContratTest extends TestCase
{
    public function test_les_routes_enregistrees_correspondent_au_contrat_exporte(): void
    {
        $contrat = json_decode(file_get_contents(base_path('contrat.json')), true, flags: JSON_THROW_ON_ERROR);
        $methodes = ['get', 'put', 'post', 'delete', 'options', 'head', 'patch', 'trace'];
        $exportees = [];
        foreach ($contrat['paths'] as $chemin => $operations) {
            foreach (array_intersect(array_keys($operations), $methodes) as $methode) {
                $exportees[] = strtoupper($methode).' '.$chemin;
            }
        }

        $enregistrees = [];
        foreach (Route::getRoutes() as $route) {
            $methodes = $route->methods();
            // Laravel ajoute automatiquement HEAD à chaque route GET.
            if (in_array('GET', $methodes, true)) {
                $methodes = array_diff($methodes, ['HEAD']);
            }
            $chemin = '/'.ltrim(str_replace('?}', '}', $route->uri()), '/');
            foreach ($methodes as $methode) {
                $enregistrees[] = $methode.' '.$chemin;
            }
        }

        $manquantes = array_diff($enregistrees, $exportees);
        $fantomes = array_diff($exportees, $enregistrees);
        self::assertSame([], $manquantes, 'Routes enregistrées sans opération exportée : '.implode(', ', $manquantes));
        self::assertSame([], $fantomes, 'Opérations exportées sans route enregistrée : '.implode(', ', $fantomes));
    }
}
