import { ChangeDetectionStrategy, Component, computed, signal } from '@angular/core';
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
  indexed: boolean;
}

interface Conversation { id: string; title: string; }

interface LibraryAnswer {
  id: string;
  question: string;
  answer: string | null;
  helpful: boolean | null;
  execution: { durationMilliseconds: number };
  sources: { documentId: string; fileName: string; chunk: number; excerpt: string; page: number | null }[];
}

@Component({
  selector: 'nexora-root',
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './app.html',
  host: { '(window:popstate)': 'onHistoryNavigation()' },
})
class App {
  private pendingHistoryNavigation = false;
  protected readonly status = signal('Verificando a conexão…');
  protected readonly checking = signal(false);
  protected readonly session = signal<Session | null>(null);
  protected readonly libraries = signal<Library[]>([]);
  protected readonly selectedLibrary = signal<Library | null>(null);
  protected readonly documents = signal<LibraryDocument[]>([]);
  protected readonly hasIndexedDocuments = computed(() => this.documents().some(document => document.indexed));
  protected readonly preview = signal<{ id: string; fileName: string; text: string } | null>(null);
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
      this.updateUrl('/', true);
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
      await this.loadLibrary(library);
      this.updateUrl(`/bibliotecas/${library.id}`);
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
      this.updateUrl(`/bibliotecas/${library.id}/conversas/${created.id}`);
      form.reset();
    });
  }

  protected async openConversation(conversation: Conversation): Promise<void> {
    const library = this.selectedLibrary();
    if (!library) return;
    await this.perform(async () => {
      this.messages.set(await (await this.request(`/api/libraries/${library.id}/conversations/${conversation.id}/messages`)).json());
      this.activeConversation.set(conversation);
      this.updateUrl(`/bibliotecas/${library.id}/conversas/${conversation.id}`);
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

  protected async renameLibrary(library: Library): Promise<void> {
    if (this.busy()) return;
    const name = window.prompt('Novo nome da biblioteca', library.name)?.trim();
    if (!name || name === library.name) return;
    await this.perform(async () => {
      const updated: Library = await (await this.request(`/api/libraries/${library.id}`, { name }, 'PUT')).json();
      this.libraries.update(items => items.map(item => item.id === updated.id ? updated : item));
      if (this.selectedLibrary()?.id === updated.id) this.selectedLibrary.set(updated);
    });
  }

  protected async deleteLibrary(library: Library): Promise<void> {
    if (this.busy() || !window.confirm(`Excluir "${library.name}" e todos os documentos, conversas e registros de auditoria? Esta ação é permanente.`)) return;
    await this.perform(async () => {
      await this.request(`/api/libraries/${library.id}`, undefined, 'DELETE');
      this.libraries.update(items => items.filter(item => item.id !== library.id));
      if (this.selectedLibrary()?.id === library.id) {
        this.updateUrl('/', true);
        this.clearLibrary();
      }
    });
  }

  protected async viewDocument(document: LibraryDocument): Promise<void> {
    const library = this.selectedLibrary();
    if (!library) return;
    await this.perform(async () => {
      this.preview.set(await (await this.request(`/api/libraries/${library.id}/documents/${document.id}`)).json());
    });
  }

  protected async deleteDocument(document: LibraryDocument): Promise<void> {
    const library = this.selectedLibrary();
    if (!library || this.busy() || !window.confirm(`Excluir "${document.fileName}" do acervo e da busca? Respostas anteriores e suas citações permanecem no histórico.`)) return;
    await this.perform(async () => {
      await this.request(`/api/libraries/${library.id}/documents/${document.id}`, undefined, 'DELETE');
      this.documents.update(items => items.filter(item => item.id !== document.id));
      if (this.preview()?.id === document.id) this.preview.set(null);
    });
  }

  protected async renameConversation(conversation: Conversation): Promise<void> {
    const library = this.selectedLibrary();
    if (!library || this.busy()) return;
    const title = window.prompt('Novo título da conversa', conversation.title)?.trim();
    if (!title || title === conversation.title) return;
    await this.perform(async () => {
      const updated: Conversation = await (await this.request(`/api/libraries/${library.id}/conversations/${conversation.id}`, { title }, 'PUT')).json();
      this.conversations.update(items => items.map(item => item.id === updated.id ? updated : item));
      if (this.activeConversation()?.id === updated.id) this.activeConversation.set(updated);
    });
  }

  protected async deleteConversation(conversation: Conversation): Promise<void> {
    const library = this.selectedLibrary();
    if (!library || this.busy() || !window.confirm(`Excluir "${conversation.title}" e todo seu histórico, incluindo a auditoria? Esta ação é permanente.`)) return;
    await this.perform(async () => {
      await this.request(`/api/libraries/${library.id}/conversations/${conversation.id}`, undefined, 'DELETE');
      this.conversations.update(items => items.filter(item => item.id !== conversation.id));
      if (this.activeConversation()?.id === conversation.id) {
        this.updateUrl(`/bibliotecas/${library.id}`, true);
        this.clearActiveConversation();
      }
    });
  }

  private clearLibrary(): void {
    this.selectedLibrary.set(null);
    this.documents.set([]);
    this.preview.set(null);
    this.conversations.set([]);
    this.clearActiveConversation();
  }

  private clearActiveConversation(): void {
    this.activeConversation.set(null);
    this.messages.set([]);
  }

  private async refreshSession(): Promise<void> {
    const response = await this.request('/api/auth/session');
    const session: Session = await response.json();
    this.libraries.set([]);
    this.clearLibrary();
    this.session.set(session);
    if (session.email) {
      const libraries = await this.request('/api/libraries');
      this.libraries.set(await libraries.json());
      await this.restoreSelection();
    }
  }

  protected onHistoryNavigation(): void {
    if (!this.session()?.email) return;
    if (this.busy()) {
      this.pendingHistoryNavigation = true;
      return;
    }
    void this.perform(() => this.restoreSelection());
  }

  private updateUrl(path: string, replace = false): void {
    if (this.pendingHistoryNavigation || window.location.pathname === path) return;
    if (replace) window.history.replaceState(null, '', path);
    else window.history.pushState(null, '', path);
  }

  private async loadLibrary(library: Library): Promise<void> {
    const path = `/api/libraries/${library.id}`;
    const [documents, conversations] = await Promise.all([
      this.request(`${path}/documents`).then(response => response.json()),
      this.request(`${path}/conversations`).then(response => response.json()),
    ]);

    this.documents.set(documents);
    this.conversations.set(conversations);
    this.preview.set(null);
    this.selectedLibrary.set(library);
    this.clearActiveConversation();
  }

  private async restoreSelection(): Promise<void> {
    const pathname = window.location.pathname;
    this.clearLibrary();
    if (pathname === '/') return;

    const route = pathname.match(/^\/bibliotecas\/([\da-f-]{36})(?:\/conversas\/([\da-f-]{36}))?\/?$/i);
    const library = this.libraries().find(item => item.id === route?.[1].toLowerCase());
    if (!library) {
      this.updateUrl('/', true);
      this.message.set('Biblioteca indisponível ou sem acesso.');
      return;
    }

    try {
      await this.loadLibrary(library);
    } catch (error) {
      if (!(error instanceof RequestError) || error.status !== 404) throw error;
      this.libraries.update(items => items.filter(item => item.id !== library.id));
      if (window.location.pathname === pathname) this.updateUrl('/', true);
      this.message.set('Biblioteca indisponível ou sem acesso.');
      return;
    }

    const conversationId = route?.[2]?.toLowerCase();
    if (!conversationId) return;
    const path = `/api/libraries/${library.id}/conversations/${conversationId}`;
    try {
      let conversation = this.conversations().find(item => item.id === conversationId);
      if (!conversation) conversation = await (await this.request(path)).json() as Conversation;
      const messages: LibraryAnswer[] = await (await this.request(`${path}/messages`)).json();
      if (!this.conversations().some(item => item.id === conversationId)) {
        this.conversations.update(items => [...items, conversation]);
      }
      this.messages.set(messages);
      this.activeConversation.set(conversation);
    } catch (error) {
      if (!(error instanceof RequestError) || error.status !== 404) throw error;
      this.conversations.update(items => items.filter(item => item.id !== conversationId));
      if (window.location.pathname === pathname) this.updateUrl(`/bibliotecas/${library.id}`, true);
      this.message.set('Conversa indisponível ou sem acesso.');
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
        this.clearLibrary();
        this.message.set('Sua sessão expirou. Carregue a sessão para entrar novamente.');
      } else {
        this.message.set(error instanceof RequestError ? error.message : 'Falha ao conectar à API.');
      }
    } finally {
      this.busy.set(false);
      if (this.pendingHistoryNavigation) {
        this.pendingHistoryNavigation = false;
        this.onHistoryNavigation();
      }
    }
  }

  private async request(path: string, body?: object, method = body === undefined ? 'GET' : 'POST'): Promise<Response> {
    const multipart = body instanceof FormData;
    const headers = new Headers({ 'X-CSRF-TOKEN': this.session()?.csrfToken ?? '' });
    if (!multipart) headers.set('Content-Type', 'application/json');
    const response = await fetch(path, method === 'GET' ? {} : {
      method,
      headers,
      body: body === undefined ? undefined : multipart ? body : JSON.stringify(body),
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
