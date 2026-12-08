import { Injectable, InjectionToken } from '@angular/core';
import { Observable, Subject, BehaviorSubject } from 'rxjs';
import { HttpClient } from '@angular/common/http';
import { BaseApiService } from './base-api.service';
import { IHashMezonAuthModel } from 'account/login/login.service';
import { AppConsts } from '@shared/AppConsts';
import { MezonWebViewEvent, MezonAppEvent } from 'types/mezon/webview';

@Injectable({
  providedIn: 'root'
})
export class MezonLoginService extends BaseApiService {
  private userHashData = new Subject<string>();
  private isInMezon = new Subject<boolean>();
  private hashDataParams = new BehaviorSubject<string>(null);
  private _isMezonEnvironment = false;

  private eventListenersRegistered = false;

  userHashData$ = this.userHashData.asObservable();
  isInMezon$ = this.isInMezon.asObservable();
  hashDataParams$ = this.hashDataParams.asObservable();

  changeUrl(): string {
     return 'Mezon';
  }

  constructor(
    http: HttpClient
  ) {
    super(http);
  }

  public setMezonHashData(hashData ?: string): void {
      if (hashData) {
        this._isMezonEnvironment = true;
        this.hashDataParams.next(hashData);
      }
  }

  public isMezonEnvironment(): boolean {
    return this._isMezonEnvironment;
  }

  public initMezonEventListeners(): void {
      if (this.eventListenersRegistered)
          return;

      this.eventListenersRegistered = true;

      if (window.Mezon && window.Mezon.WebView) {
          this.ping();
          this.sendBotId();

          this.listenToPong();
          this.listenToUserHashInfo();
      }
  }
  
    ping() {
        window.Mezon.WebView.postEvent("PING" as MezonWebViewEvent, { message: "PING" }, () => { })
    }

    listenToPong() {
        window.Mezon.WebView.onEvent("PONG" as MezonAppEvent, () => {
            this.isInMezon.next(true);
        });
    }

    sendBotId() {
        window.Mezon.WebView.postEvent("SEND_BOT_ID" as MezonWebViewEvent, { appId: AppConsts.mezonAppId }, () => { })
    }

    listenToUserHashInfo() {
        window.Mezon.WebView.onEvent("USER_HASH_INFO" as MezonAppEvent, async (_, userHashData: any) => {
            this.userHashData.next(userHashData.message.web_app_data);
        });
    }

    removeEventListeners() {
        window.Mezon.WebView.offEvent("CURRENT_USER_INFO" as MezonAppEvent, () => { })
        window.Mezon.WebView.offEvent("USER_HASH_INFO" as MezonAppEvent, () => { })
    }
      
  redirectToOAuth() {
    window.location.href = `${this.baseUrl}/api/TokenAuth/MezonRedirect`;
  }

  getSilenetOathUrl(): Observable<any> {
    return this.http.get<string>(`${this.baseUrl}/api/TokenAuth/MezonSilentOAuthUrl`, { withCredentials: true });
  }

  mezonAuthenticate(token: string, state?: string): Observable<any> {
    return this.http.post(
      this.baseUrl + '/api/TokenAuth/MezonAuthenticate',
      { token: token, state: state },
      { withCredentials: true }
    );
  }

  mezonHashAuthenticate(authDto: IHashMezonAuthModel): Observable<any> {
    return this.http.post(this.baseUrl + '/api/TokenAuth/MezonHashAuthenticate', authDto);
  }
}
