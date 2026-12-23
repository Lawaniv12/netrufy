import { Component, Input } from '@angular/core';
import { IconComponent, IconName } from '../icon/icon.component';

@Component({
  selector: 'app-empty-state',
  standalone: true,
  imports: [IconComponent],
  template: `
    <div class="ws-empty py-10">
      <span class="ws-empty-icon"><app-icon [name]="icon" [size]="20" /></span>
      <h3 class="ws-empty-title">{{ title }}</h3>
      <p class="ws-empty-text">{{ message }}</p>
    </div>
  `,
})
export class EmptyStateComponent {
  @Input() title = 'Nothing here yet';
  @Input() message = 'This section is empty right now.';
  @Input() icon: IconName = 'sparkles';
}
