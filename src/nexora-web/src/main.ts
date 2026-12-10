import { ChangeDetectionStrategy, Component, signal } from '@angular/core';
import { bootstrapApplication } from '@angular/platform-browser';

interface Session {
  email: string | null;
  csrfToken: string;
  canRegister: boolean;
}

interface Library {
  id: string;
  name: string;
}

interface LibraryDocument {
  id: string;
  fileName: string;
  status: 'processed';
  indexed: boolean;
}

interface Conversation { id: string; title: string; }

interface LibraryAnswer {
  id: string;
  question: string;
  answer: string | null;
  helpful: boolean | null;
  execution: { status: string; durationMilliseconds: number };
  sources: { documentId: string; fileName: string; chunk: number; excerpt: string; page: number | null }[];
}

@Component({
  selector: 'nexora-root',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <main>
      <h1>Nexora</h1>
      <p aria-live="polite">{{ status() }}</p>
      <button type="button" [disabled]="checking()" (click)="checkReadiness()">Verificar conexão</button>

      @if (session(); as activeSession) {
        @if (activeSession.email) {
          <section aria-labelledby="libraries-title">
            <header>
              <div>
                <h2 id="libraries-title">Minhas bibliotecas</h2>
                <p>{{ activeSession.email }}</p>
              </div>
              <button type="button" [disabled]="busy()" (click)="logout()">Sair</button>
            </header>
            <form (submit)="createLibrary($event, libraryName.value)">
              <label for="library-name">Nome da biblioteca</label>
              <input #libraryName id="library-name" name="name" maxlength="120" required>
              <button [disabled]="busy()">Criar biblioteca</button>
            </form>
            <ul>
              @for (library of libraries(); track library.id) {
                <li>
                  <button type="button" class="library-link" [disabled]="busy()"
                    [attr.aria-pressed]="selectedLibrary()?.id === library.id" (click)="openLibrary(library)">
                    {{ library.name }}
                  </button>
                </li>
              } @empty {
                <li>Nenhuma biblioteca criada.</li>
              }
            </ul>
          </section>
          @if (selectedLibrary(); as library) {
            <section aria-labelledby="documents-title">
              <h2 id="documents-title">Documentos de {{ library.name }}</h2>
              <form (submit)="uploadDocument($event, fileInput)">
                <label for="document-file">TXT em UTF-8 ou PDF textual, até 1 MiB</label>
                <input #fileInput id="document-file" type="file" accept=".txt,.pdf,text/plain,application/pdf" required>
                <button [disabled]="busy()">Enviar arquivo</button>
              </form>
              <ul aria-live="polite">
                @if (pendingFile(); as fileName) {
                  <li>{{ fileName }} — Processando…</li>
                }
                @for (document of documents(); track document.id) {
                  <li>
                    {{ document.fileName }}
                    @if (document.indexed) {
                      <span> · Indexado</span>
                    } @else {
                      <button type="button" class="library-link" [disabled]="busy()"
                        (click)="indexDocument(document)">
                        {{ indexing() === document.id ? 'Indexando…' : 'Indexar para busca' }}
                      </button>
                    }
                  </li>
                } @empty {
                  @if (!pendingFile()) { <li>Nenhum documento enviado.</li> }
                }
              </ul>
            </section>
              <section aria-labelledby="question-title">
                <h2 id="question-title">Pergunte à biblioteca</h2>
                <form (submit)="createConversation($event, title.value)">
                  <label for="conversation-title">Nova conversa</label>
                  <input #title id="conversation-title" maxlength="120" required placeholder="Título da conversa">
                  <button [disabled]="busy()">Criar conversa</button>
                </form>
                <ul>
                  @for (conversation of conversations(); track conversation.id) {
                    <li><button type="button" class="library-link" [disabled]="busy()"
                      [attr.aria-pressed]="activeConversation()?.id === conversation.id"
                      (click)="openConversation(conversation)">{{ conversation.title }}</button></li>
                  }
                </ul>
                @if (activeConversation() && hasIndexedDocuments()) {
                <form (submit)="ask($event, question.value)">
                  <label for="question">Sua pergunta</label>
                  <input #question id="question" name="question" maxlength="1000" required>
                  <button [disabled]="busy()">{{ asking() ? 'Buscando resposta…' : 'Perguntar' }}</button>
                </form>
                }
                @for (result of messages(); track result.id) {
                  <div aria-live="polite">
                    <p><strong>Você:</strong> {{ result.question }}</p>
                    @if (result.answer !== null) {
                      <p class="library-answer">{{ result.answer }}</p>
                      <p>Tempo: {{ result.execution.durationMilliseconds }} ms</p>
                      <button type="button" class="secondary" [disabled]="busy()" [attr.aria-pressed]="result.helpful === true" (click)="feedback(result, true)">Útil</button>
                      <button type="button" class="secondary" [disabled]="busy()" [attr.aria-pressed]="result.helpful === false" (click)="feedback(result, false)">Não útil</button>
                    } @else {
                      <p>Não foi possível responder a esta pergunta.</p>
                    }
                    @if (result.sources.length) {
                      <h3>Fontes</h3>
                      <ol>
                        @for (source of result.sources; track source.documentId + ':' + source.chunk) {
                          <li>
                            <strong>{{ source.fileName }} @if (source.page) { · Página {{ source.page }} } · Trecho {{ source.chunk }}</strong>
                            <blockquote>{{ source.excerpt }}</blockquote>
                          </li>
                        }
                      </ol>
                    }
                  </div>
                }
              </section>
          }
        } @else {
          <section aria-labelledby="login-title">
            <h2 id="login-title">{{ registering() ? 'Criar conta' : 'Entrar' }}</h2>
            <form (submit)="authenticate($event, email.value, password.value)">
              <label for="email">E-mail</label>
              <input #email id="email" name="email" type="email" autocomplete="username" maxlength="254" required>
              <label for="password">Senha</label>
              <input #password id="password" name="password" type="password"
                [attr.autocomplete]="registering() ? 'new-password' : 'current-password'"
                [attr.minlength]="registering() ? 12 : null" maxlength="128" required>
              <button [disabled]="busy()">{{ registering() ? 'Criar conta' : 'Entrar' }}</button>
            </form>
            @if (activeSession.canRegister) {
              <button class="secondary" type="button" [disabled]="busy()" (click)="toggleRegistration()">
                {{ registering() ? 'Voltar para entrar' : 'Criar uma conta' }}
              </button>
            }
          </section>
        }
      } @else {
        <button type="button" [disabled]="busy()" (click)="loadAccount()">Carregar sessão</button>
      }
      @if (message()) {
        <p role="status">{{ message() }}</p>
      }
    </main>
  `,
})
class App {
  protected readonly status = signal('Verificando a conexão…');
  protected readonly checking = signal(false);
  protected readonly session = signal<Session | null>(null);
  protected readonly libraries = signal<Library[]>([]);
  protected readonly selectedLibrary = signal<Library | null>(null);
  protected readonly documents = signal<LibraryDocument[]>([]);
  protected readonly pendingFile = signal<string | null>(null);
  protected readonly indexing = signal<string | null>(null);
  protected readonly asking = signal(false);
  protected readonly conversations = signal<Conversation[]>([]);
  protected readonly activeConversation = signal<Conversation | null>(null);
  protected readonly messages = signal<LibraryAnswer[]>([]);
  protected readonly registering = signal(false);
  protected readonly busy = signal(false);
  protected readonly message = signal('');

  constructor() {
    void this.checkReadiness();
    void this.loadAccount();
  }

  protected toggleRegistration(): void {
    this.registering.update(value => !value);
    this.message.set('');
  }

  protected async loadAccount(): Promise<void> {
    await this.perform(() => this.refreshSession());
  }

  protected async authenticate(event: Event, email: string, password: string): Promise<void> {
    event.preventDefault();
    const form = event.currentTarget as HTMLFormElement;
    await this.perform(async () => {
      if (this.registering()) {
        await this.request('/api/auth/register', { email, password });
        form.reset();
        this.registering.set(false);
        this.message.set('Conta criada. Entre com suas credenciais.');
        return;
      }

      await this.request('/api/auth/login', { email, password });
      form.reset();
      await this.refreshSession();
    });
  }

  protected async logout(): Promise<void> {
    await this.perform(async () => {
      await this.request('/api/auth/logout', {});
      await this.refreshSession();
    });
  }

  protected async createLibrary(event: Event, name: string): Promise<void> {
    event.preventDefault();
    const form = event.currentTarget as HTMLFormElement;
    await this.perform(async () => {
      const response = await this.request('/api/libraries', { name });
      const library: Library = await response.json();
      this.libraries.update(items => [library, ...items]);
      form.reset();
    });
  }

  protected async openLibrary(library: Library): Promise<void> {
    await this.perform(async () => {
      const response = await this.request(`/api/libraries/${library.id}/documents`);
      this.documents.set(await response.json());
      this.selectedLibrary.set(library);
      this.clearConversation();
      this.conversations.set(await (await this.request(`/api/libraries/${library.id}/conversations`)).json());
    });
  }

  protected async uploadDocument(event: Event, input: HTMLInputElement): Promise<void> {
    event.preventDefault();
    const library = this.selectedLibrary();
    const file = input.files?.[0];
    if (!library || !file) return;

    await this.perform(async () => {
      this.pendingFile.set(file.name);
      const body = new FormData();
      body.append('file', file);
      try {
        const response = await this.request(`/api/libraries/${library.id}/documents`, body);
        const document: LibraryDocument = await response.json();
        this.documents.update(items => [document, ...items]);
        input.value = '';
      } finally {
        this.pendingFile.set(null);
      }
    });
  }

  protected hasIndexedDocuments(): boolean {
    return this.documents().some(document => document.indexed);
  }

  protected async indexDocument(document: LibraryDocument): Promise<void> {
    const library = this.selectedLibrary();
    if (!library) return;
    await this.perform(async () => {
      this.indexing.set(document.id);
      try {
        await this.request(`/api/libraries/${library.id}/documents/${document.id}/index`, {});
        this.documents.update(items => items.map(item => item.id === document.id ? { ...item, indexed: true } : item));
      } finally {
        this.indexing.set(null);
      }
    });
  }

  protected async createConversation(event: Event, title: string): Promise<void> {
    event.preventDefault();
    const library = this.selectedLibrary();
    if (!library) return;
    const form = event.currentTarget as HTMLFormElement;
    await this.perform(async () => {
      const created: Conversation = await (await this.request(`/api/libraries/${library.id}/conversations`, { title })).json();
      this.conversations.update(items => [created, ...items]);
      this.activeConversation.set(created);
      this.messages.set([]);
      form.reset();
    });
  }

  protected async openConversation(conversation: Conversation): Promise<void> {
    const library = this.selectedLibrary();
    if (!library) return;
    await this.perform(async () => {
      this.messages.set(await (await this.request(`/api/libraries/${library.id}/conversations/${conversation.id}/messages`)).json());
      this.activeConversation.set(conversation);
    });
  }

  protected async ask(event: Event, text: string): Promise<void> {
    event.preventDefault();
    const library = this.selectedLibrary();
    const conversation = this.activeConversation();
    if (!library || !conversation) return;
    const form = event.currentTarget as HTMLFormElement;
    await this.perform(async () => {
      this.asking.set(true);
      const path = `/api/libraries/${library.id}/conversations/${conversation.id}/messages`;
      try {
        const response = await this.request(path, { text });
        const result: LibraryAnswer = await response.json();
        this.messages.update(items => [...items, result]);
        form.reset();
      } catch (error) {
        try { this.messages.set(await (await this.request(path)).json()); } catch { /* Keep the original request error. */ }
        throw error;
      } finally {
        this.asking.set(false);
      }
    });
  }

  protected async feedback(result: LibraryAnswer, helpful: boolean): Promise<void> {
    const library = this.selectedLibrary();
    const conversation = this.activeConversation();
    if (!library || !conversation) return;
    await this.perform(async () => {
      await this.request(`/api/libraries/${library.id}/conversations/${conversation.id}/messages/${result.id}/feedback`, { helpful });
      this.messages.update(items => items.map(item => item.id === result.id ? { ...item, helpful } : item));
    });
  }

  private clearConversation(): void {
    this.conversations.set([]);
    this.activeConversation.set(null);
    this.messages.set([]);
  }

  private async refreshSession(): Promise<void> {
    const response = await this.request('/api/auth/session');
    const session: Session = await response.json();
    this.libraries.set([]);
    this.selectedLibrary.set(null);
    this.documents.set([]);
    this.clearConversation();
    this.session.set(session);
    if (session.email) {
      const libraries = await this.request('/api/libraries');
      this.libraries.set(await libraries.json());
    }
  }

  private async perform(action: () => Promise<void>): Promise<void> {
    if (this.busy()) return;
    this.busy.set(true);
    this.message.set('');
    try {
      await action();
    } catch (error) {
      if (error instanceof RequestError && error.status === 401 && this.session()?.email) {
        this.session.set(null);
        this.libraries.set([]);
        this.selectedLibrary.set(null);
        this.documents.set([]);
        this.clearConversation();
        this.message.set('Sua sessão expirou. Carregue a sessão para entrar novamente.');
      } else {
        this.message.set(error instanceof RequestError ? error.message : 'Falha ao conectar à API.');
      }
    } finally {
      this.busy.set(false);
    }
  }

  private async request(path: string, body?: object): Promise<Response> {
    const multipart = body instanceof FormData;
    const headers = new Headers({ 'X-CSRF-TOKEN': this.session()?.csrfToken ?? '' });
    if (!multipart) headers.set('Content-Type', 'application/json');
    const response = await fetch(path, body === undefined ? {} : {
      method: 'POST',
      headers,
      body: multipart ? body : JSON.stringify(body),
    });
    if (response.ok) return response;
    const problem = await response.json().catch(() => null);
    const messages: Record<number, string> = {
      401: 'E-mail ou senha inválidos.',
      409: 'Já existe uma conta com esse e-mail.',
      413: 'O arquivo deve ter até 1 MiB.',
      429: 'Muitas tentativas. Aguarde um minuto e tente novamente.',
    };
    throw new RequestError(response.status, problem?.title && [400, 409, 502, 503, 504].includes(response.status)
      ? problem.title : messages[response.status] ?? 'Não foi possível concluir a operação.');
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

class RequestError extends Error {
  constructor(readonly status: number, message: string) {
    super(message);
  }
}

void bootstrapApplication(App);
