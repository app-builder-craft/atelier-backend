<?php

namespace App\Http\Requests;

use Illuminate\Foundation\Http\FormRequest;
use Illuminate\Validation\Validator;

/**
 * Seul le corps JSON compte, et tout champ sans règle est refusé.
 * FormRequest::failOnUnknownFields() laisserait passer _token, _method et *_confirmation.
 */
abstract class CorpsFerme extends FormRequest
{
    /** @return array<string, list<string>> */
    abstract public function rules(): array;

    /** @return array<array-key, mixed> */
    public function validationData(): array
    {
        $corps = $this->getContent();
        abort_unless($this->isJson() && str_starts_with(ltrim($corps), '{') && json_validate($corps), 422);

        return $this->json()->all();
    }

    public function withValidator(Validator $validator): void
    {
        $validator->after(function (Validator $validator): void {
            foreach (array_keys(array_diff_key($this->json()->all(), $this->rules())) as $champ) {
                $validator->errors()->add((string) $champ, 'Champ inconnu.');
            }
        });
    }
}
