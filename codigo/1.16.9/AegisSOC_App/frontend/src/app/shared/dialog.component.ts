import {
  AfterViewInit,
  Component,
  ElementRef,
  EventEmitter,
  OnDestroy,
  Output,
  ViewChild,
  Input,
} from "@angular/core";
@Component({
  selector: "app-dialog",
  standalone: true,
  template: `<dialog
    #dialog
    (click)="backdrop($event)"
    (cancel)="cancel($event)"
    [attr.aria-labelledby]="'dialog-title'"
  >
    <header class="dialog-head">
      <div>
        <div class="eyebrow">{{ eyebrow }}</div>
        <h2 id="dialog-title">{{ title }}</h2>
      </div>
      <button
        type="button"
        class="icon-btn"
        aria-label="Cerrar ventana"
        [disabled]="busy"
        (click)="closed.emit()"
      >
        ×
      </button>
    </header>
    <ng-content />
  </dialog>`,
})
export class DialogComponent implements AfterViewInit, OnDestroy {
  @Input() title = "Detalle";
  @Input() eyebrow = "AEGISSOC";
  @Input() busy = false;
  @Output() closed = new EventEmitter<void>();
  @ViewChild("dialog") dialog!: ElementRef<HTMLDialogElement>;
  private previous: HTMLElement | null = null;
  ngAfterViewInit() {
    this.previous = document.activeElement as HTMLElement;
    this.dialog.nativeElement.showModal();
    this.dialog.nativeElement
      .querySelector<HTMLElement>("input,select,textarea")
      ?.focus();
  }
  ngOnDestroy() {
    this.dialog.nativeElement.close();
    this.previous?.focus();
  }
  cancel(e: Event) {
    e.preventDefault();
    if (!this.busy) this.closed.emit();
  }
  backdrop(e: MouseEvent) {
    if (e.target === this.dialog.nativeElement) {
      const r = this.dialog.nativeElement.getBoundingClientRect();
      if (
        !this.busy &&
        (e.clientX < r.left ||
          e.clientX > r.right ||
          e.clientY < r.top ||
          e.clientY > r.bottom)
      )
        this.closed.emit();
    }
  }
}
