import { ChangeDetectionStrategy, Component } from '@angular/core';
import { RouterOutlet } from '@angular/router';
import { Pregunta } from '@shared/pregunta';

@Component({
  selector: 'app-root',
  imports: [RouterOutlet, Pregunta],
  template: '<router-outlet /><app-pregunta />',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class App {}
