import { Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { IconComponent } from '../../shared/icon/icon.component';
import { LogoComponent } from '../../shared/logo/logo.component';
import { SiteFooterComponent } from '../../shared/site-footer/site-footer.component';

@Component({
  selector: 'app-landing',
  standalone: true,
  imports: [FormsModule, RouterLink, IconComponent, LogoComponent, SiteFooterComponent],
  templateUrl: './landing.component.html',
  styleUrl: './landing.component.scss',
})
export class LandingComponent {
  private readonly router = inject(Router);
  readonly query = signal('');
  readonly popular = ['Doctor', 'Photographer', 'Web development', 'Accountant'];

  search() {
    const query = this.query().trim();
    this.router.navigate(['/directory'], { queryParams: query ? { q: query } : {} });
  }
}
