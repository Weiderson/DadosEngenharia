import { NgModule } from '@angular/core';
import { RouterModule, Routes } from '@angular/router';
import { autenticacaoGuard } from './autenticacao.guard';

const routes: Routes = [
  {
    path: '',
    pathMatch: 'full',
    canActivate: [autenticacaoGuard],
    loadComponent: () => import('./app').then(m => m.App),
    title: 'Painel · DadosEngenharia'
  },
  {
    path: 'entrar',
    loadComponent: () => import('./login').then(m => m.Login),
    title: 'Entrar · DadosEngenharia'
  },
  {
    path: 'sobre',
    loadComponent: () => import('./sobre').then(m => m.Sobre),
    title: 'Sobre · DadosEngenharia'
  },
  { path: '**', redirectTo: '' }
];

@NgModule({
  imports: [RouterModule.forRoot(routes, { useHash: true, scrollPositionRestoration: 'enabled' })],
  exports: [RouterModule]
})
export class AppRoutingModule { }
