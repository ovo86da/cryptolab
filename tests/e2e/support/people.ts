// Las cuatro personas del seed de desarrollo (RF-01, T12) con sus cuentas. Son datos
// ficticios del laboratorio: los mismos que muestra la guía de la demostración.
export interface Person {
  key: string;
  email: string;
  password: string;
  /** Semilla TOTP en base32. dora no tiene: la activa en la demostración (RF-12). */
  totp?: string;
  checking: { id: string; number: string };
  savings: { id: string; number: string };
}

export const ana: Person = {
  key: 'ana',
  email: 'ana@cryptolab.test',
  password: 'Ana-Laboratorio-1',
  totp: 'AAAAAAAABBBBBBBBCCCCCCCCDDDDDDDD',
  checking: { id: '11111111-1111-4111-8111-111111111101', number: '4819203746' },
  savings: { id: '11111111-1111-4111-8111-111111111102', number: '9028173645' },
};

export const bruno: Person = {
  key: 'bruno',
  email: 'bruno@cryptolab.test',
  password: 'Bruno-Laboratorio-1',
  totp: 'BBBBBBBBCCCCCCCCDDDDDDDDEEEEEEEE',
  checking: { id: '22222222-2222-4222-8222-222222222201', number: '7350192846' },
  savings: { id: '22222222-2222-4222-8222-222222222202', number: '1509283746' },
};

export const carla: Person = {
  key: 'carla',
  email: 'carla@cryptolab.test',
  password: 'Carla-Laboratorio-1',
  totp: 'CCCCCCCCDDDDDDDDEEEEEEEEFFFFFFFF',
  checking: { id: '33333333-3333-4333-8333-333333333301', number: '8647201935' },
  savings: { id: '33333333-3333-4333-8333-333333333302', number: '3901748265' },
};

export const dora: Person = {
  key: 'dora',
  email: 'dora@cryptolab.test',
  password: 'Dora-Laboratorio-1',
  checking: { id: '44444444-4444-4444-8444-444444444401', number: '6284019375' },
  savings: { id: '44444444-4444-4444-8444-444444444402', number: '2175938406' },
};

export const people = { ana, bruno, carla, dora };
