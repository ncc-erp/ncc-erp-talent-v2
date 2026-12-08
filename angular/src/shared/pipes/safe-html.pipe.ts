import { DomSanitizer } from '@angular/platform-browser';
import { PipeTransform, Pipe, SecurityContext } from '@angular/core';

@Pipe({ name: 'safeHtml' })
export class SafeHtmlPipe implements PipeTransform {
    constructor(private sanitized: DomSanitizer) {}
    transform(value: any): string {
        return this.sanitized.sanitize(SecurityContext.HTML, value) ?? '';
    }
}
