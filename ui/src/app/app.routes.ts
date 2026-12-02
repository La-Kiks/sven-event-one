import { Routes } from '@angular/router';
import { LandingComponent } from './pages/landing/landing.component';
import { AuthGuard } from './services/auth/auth.guard';
import { USER_ROLE } from './models/user-role';
import { NotFoundComponent } from './pages/not-found/not-found.component';

export const routes: Routes = [
    { path: "", component: LandingComponent },
    { path: "inscription", loadComponent: () => import('./pages/inscription/inscription.component').then(m => m.InscriptionComponent) },
    { path: "politique-de-confidentialite", loadComponent: () => import('./pages/legal/legal.component').then(m => m.LegalComponent) },
    { path: "payment-success", loadComponent: () => import('./pages/payment-success/payment-success.component').then(m => m.PaymentSuccessComponent) },
    { path: "payment-cancel", loadComponent: () => import('./pages/payment-cancel/payment-cancel.component').then(m => m.PaymentCancelComponent) },
    { path: "login", loadComponent: () => import('./pages/login/login.component').then(m => m.LoginComponent) },
    { path: "mot-de-passe-oublie", loadComponent: () => import('./pages/forgot-password/forgot-password.component').then(m => m.ForgotPasswordComponent) },
    { path: "activer-compte", loadComponent: () => import('./pages/activate-account/activate-account.component').then(m => m.ActivateAccountComponent) },
    { path: "mon-equipe", loadComponent: () => import('./pages/my-team/my-team.component').then(m => m.MyTeamComponent), canActivate: [AuthGuard], data: { role: USER_ROLE.user } },
    { path: "teams", loadComponent: () => import('./pages/teams/teams.component').then(m => m.TeamsComponent), canActivate: [AuthGuard], data: { role: USER_ROLE.admin } },
    { path: "players", loadComponent: () => import('./pages/players/players.component').then(m => m.PlayersComponent), canActivate: [AuthGuard], data: { role: USER_ROLE.admin } },
    { path: "annonce", loadComponent: () => import('./pages/announcement/announcement.component').then(m => m.AnnouncementComponent), canActivate: [AuthGuard], data: { role: USER_ROLE.admin } },
    { path: "desabonnement", loadComponent: () => import('./pages/unsubscribe/unsubscribe.component').then(m => m.UnsubscribeComponent) },
    { path: '**', component: NotFoundComponent },
];
