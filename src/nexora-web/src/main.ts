import { ChangeDetectionStrategy, Component, signal } from '@angular/core';
import { bootstrapApplication } from '@angular/platform-browser';

@Component({
  selector: 'nexora-root',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <main>
      <h1>Nexora</h1>
      <p aria-live="polite">{{ status() }}</p>
      <button type="button" [disabled]="checking()" (click)="checkReadiness()">Verificar conexão</button>
    </main>
  `,
})
class App {
  protected readonly status = signal('Verificando a conexão…');
  protected readonly checking = signal(false);

  constructor() {
    void this.checkReadiness();
  }

  protected async checkReadiness(): Promise<void> {
    this.checking.set(true);
    this.status.set('Verificando a conexão…');

    try {
      const response = await fetch('/health/ready', { signal: AbortSignal.timeout(8000) });
      const status = (await response.text()).trim();
      this.status.set(response.ok && status === 'Healthy'
        ? 'API e banco disponíveis.'
        : 'API ou banco indisponível.');
    } catch {
      this.status.set('API ou banco indisponível.');
    } finally {
      this.checking.set(false);
    }
  }
}

void bootstrapApplication(App);
