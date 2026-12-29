import { registerLocaleData } from '@angular/common';
import localePt from '@angular/common/locales/pt';
import { provideHttpClient, withInterceptors, withNoXsrfProtection } from '@angular/common/http';
import { LOCALE_ID, NgModule, provideBrowserGlobalErrorListeners } from '@angular/core';
import { BrowserModule } from '@angular/platform-browser';
import {
  LucideActivity,
  LucideArrowLeftRight,
  LucideEye,
  LucideInfo,
  LucideLayoutDashboard,
  LucideLogIn,
  LucideLogOut,
  LucideShieldCheck
} from '@lucide/angular';
import { AppRoutingModule } from './app-routing-module';
import { csrfInterceptor } from './csrf.interceptor';
import { Shell } from './shell';

registerLocaleData(localePt);

@NgModule({
  declarations: [
    Shell
  ],
  imports: [
    BrowserModule,
    LucideActivity,
    LucideArrowLeftRight,
    LucideEye,
    LucideInfo,
    LucideLayoutDashboard,
    LucideLogIn,
    LucideLogOut,
    LucideShieldCheck,
    AppRoutingModule
  ],
  providers: [
    provideBrowserGlobalErrorListeners(),
    provideHttpClient(
      withNoXsrfProtection(),
      withInterceptors([csrfInterceptor])
    ),
    { provide: LOCALE_ID, useValue: 'pt-BR' },
  ],
  bootstrap: [Shell]
})
export class AppModule { }
