<?php

use App\Http\Controllers\SessionController;
use Illuminate\Support\Facades\Route;

Route::post('/sessions', [SessionController::class, 'store'])
    ->withoutMiddleware('auth:sanctum')->name('entrer');
Route::get('/sessions', [SessionController::class, 'show'])->name('relireSession');
Route::delete('/sessions', [SessionController::class, 'destroy'])->name('sortir');

require __DIR__.'/metier.php';
