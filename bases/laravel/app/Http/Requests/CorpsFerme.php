<?php

namespace App\Http\Requests;

use Illuminate\Foundation\Http\FormRequest;
use Illuminate\Support\Arr;
use Illuminate\Validation\ValidationRuleParser;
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

        // Sauter les paires d’antislashs avant de chercher un nul JSON.
        abort_if(preg_match('~\x5c\x5c(*SKIP)(*F)|\x5cu0000|\x00~', $corps) === 1, 422);

        return $this->json()->all();
    }

    public function withValidator(Validator $validator): void
    {
        $regles = $validator->getRules();
        $champs = array_fill_keys(array_keys($regles), true);
        foreach ($regles as $champ => $contraintes) {
            foreach ($contraintes as $contrainte) {
                if (is_string($contrainte) && str_starts_with($contrainte, 'array:')) {
                    foreach (ValidationRuleParser::parse($contrainte)[1] as $cle) {
                        $champs[$champ.'.'.$cle] = true;
                    }
                }
            }
        }

        // Laravel a développé les jokers et protégé les points littéraux.
        $inconnus = array_diff_key(Arr::dot($validator->getData()), $champs);
        $validator->after(static function (Validator $validator) use ($inconnus): void {
            if ($inconnus !== []) {
                $validator->errors()->add('corps', 'Champ inconnu.');
            }
        });
    }
}
