import { TestBed } from '@angular/core/testing';
import { Sobre } from './sobre';

describe('Sobre', () => {
  it('apresenta os fluxos, o autor e os links locais e profissionais', () => {
    const fixture = TestBed.createComponent(Sobre);
    fixture.detectChanges();
    const page: HTMLElement = fixture.nativeElement;
    expect(page.querySelectorAll('figure').length).toBe(2);
    expect(page.querySelector('#autor')?.textContent).toBe('Weiderson Mendes Queiroz');
    expect(page.querySelector('img')?.getAttribute('src')).toBe('weiderson-perfil.webp');
    for (const url of ['/api/simulacao/status', '/scalar/v1', 'https://github.com/Weiderson',
                       'https://www.linkedin.com/in/weiderson/']) {
      expect(page.querySelector('a[href="' + url + '"]')?.getAttribute('rel')).toContain('noopener');
    }
    for (const name of ['simulacao.ativa', 'simulacao.restante', '.simulacao.lock', '.processamento.lock']) {
      expect(page.textContent).toContain(name);
    }
  });
});
