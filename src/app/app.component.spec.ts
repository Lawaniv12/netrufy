import { fakeAsync, flushMicrotasks, TestBed, tick } from '@angular/core/testing';
import { Router } from '@angular/router';
import { RouterTestingModule } from '@angular/router/testing';
import { AppComponent } from './app.component';
import { AuthService } from './core/services/auth.service';
import { RealtimeService } from './core/services/realtime.service';

describe('AppComponent', () => {
  let auth: jasmine.SpyObj<AuthService>;

  beforeEach(async () => {
    auth = jasmine.createSpyObj<AuthService>('AuthService', ['isAuthed', 'profile', 'signOut']);
    auth.isAuthed.and.returnValue(true);
    auth.profile.and.returnValue(null);
    auth.signOut.and.resolveTo();

    await TestBed.configureTestingModule({
      imports: [AppComponent, RouterTestingModule],
      providers: [
        { provide: AuthService, useValue: auth },
        { provide: RealtimeService, useValue: { on: () => () => undefined } },
      ],
    }).compileComponents();
  });

  it('should create the app', () => {
    const fixture = TestBed.createComponent(AppComponent);
    const app = fixture.componentInstance;
    expect(app).toBeTruthy();
  });

  it('should sign out after the inactivity timeout', fakeAsync(() => {
    const fixture = TestBed.createComponent(AppComponent);
    const app = fixture.componentInstance;
    const router = TestBed.inject(Router);

    spyOn(router, 'navigate').and.resolveTo(true);
    spyOn(app as any, 'signOut').and.callThrough();

    tick(20 * 60 * 1000);
    flushMicrotasks();

    expect((app as any).signOut).toHaveBeenCalled();
    expect(auth.signOut).toHaveBeenCalled();
  }));
});
