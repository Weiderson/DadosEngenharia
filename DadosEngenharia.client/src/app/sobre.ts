import { Component, isDevMode } from '@angular/core';
import { LucideActivity, LucideArrowUpRight, LucideCloud, LucideLockKeyhole, LucideWorkflow } from '@lucide/angular';

@Component({
  selector: 'app-sobre',
  standalone: true,
  imports: [LucideActivity, LucideArrowUpRight, LucideCloud, LucideLockKeyhole, LucideWorkflow],
  templateUrl: './sobre.html',
  styleUrl: './sobre.css'
})
export class Sobre {
  // O servidor só registra o Scalar em Development.
  readonly mostrarScalar = isDevMode();
}
