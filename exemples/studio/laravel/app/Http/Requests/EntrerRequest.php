<?php

namespace App\Http\Requests;

use Illuminate\Foundation\Http\FormRequest;
use Illuminate\Validation\Validator;

class EntrerRequest extends FormRequest
{
    /** @return array<string, list<string>> */
    public function rules(): array
    {
        return [
            'identifiant' => ['present', 'string', 'min:1'],
            'mot_de_passe' => ['present', 'string', 'min:1'],
        ];
    }

    public function withValidator(Validator $validator): void
    {
        $validator->addRules(['_token' => 'missing', '_method' => 'missing']);
    }

    /** @return array<array-key, mixed> */
    public function validationData(): array
    {
        return $this->isJson() ? $this->json()->all() : [];
    }
}
