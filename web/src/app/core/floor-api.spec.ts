import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { firstValueFrom } from 'rxjs';
import { beforeEach, describe, expect, it } from 'vitest';
import { FloorApi } from './floor-api';

describe('FloorApi', () => {
  let api: FloorApi;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    api = TestBed.inject(FloorApi);
    http = TestBed.inject(HttpTestingController);
  });

  it('posts a power cut for a section', async () => {
    const result = firstValueFrom(api.cutPower('RA', 60));

    const request = http.expectOne('/api/scenarios/power-cut');
    expect(request.request.method).toBe('POST');
    expect(request.request.body).toEqual({ sectionCode: 'RA', durationSeconds: 60 });
    request.flush({ message: 'Power cut in Ring Spinning A for 60 seconds.' }, { status: 202, statusText: 'Accepted' });

    await expect(result).resolves.toEqual({ message: 'Power cut in Ring Spinning A for 60 seconds.' });
  });

  it('uses the problem detail from the API as the error message', async () => {
    const result = firstValueFrom(api.restorePower());

    http
      .expectOne('/api/scenarios/restore')
      .flush(
        { title: 'Simulator unavailable', detail: 'The simulator is not connected to the broker.' },
        { status: 503, statusText: 'Service Unavailable' },
      );

    await expect(result).rejects.toThrow('The simulator is not connected to the broker.');
  });

  it('explains rate limiting in plain words', async () => {
    const result = firstValueFrom(api.restorePower());

    http.expectOne('/api/scenarios/restore').flush(null, { status: 429, statusText: 'Too Many Requests' });

    await expect(result).rejects.toThrow(/Too many demo actions/);
  });

  it('says when the API cannot be reached', async () => {
    const result = firstValueFrom(api.getLayout());

    http.expectOne('/api/floor').error(new ProgressEvent('error'), { status: 0 });

    await expect(result).rejects.toThrow(/Cannot reach the MillPulse API/);
  });
});
