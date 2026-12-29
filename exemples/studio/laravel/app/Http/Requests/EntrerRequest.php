<?php

namespace App\Http\Requests;

class EntrerRequest extends CorpsFerme
{
    /** @return array<string, list<string>> */
    public function rules(): array
    {
        return [
            'identifiant' => ['present', 'string', 'min:1'],
            'mot_de_passe' => ['present', 'string', 'min:1'],
        ];
    }
}
