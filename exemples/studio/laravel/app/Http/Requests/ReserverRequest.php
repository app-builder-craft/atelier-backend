<?php

namespace App\Http\Requests;

class ReserverRequest extends CorpsFerme
{
    /** @return array<string, list<string>> */
    public function rules(): array
    {
        return [
            'creneau' => ['present', 'string', 'min:1'],
        ];
    }
}
