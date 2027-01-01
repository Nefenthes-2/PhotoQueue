/-
Проверка защищаемых снимков по резервному порядку FIFO.
Абсолютное время в целых тиках. Любое положительное число исполнителей.
Оценки U фиксированы. Пришедшие позже не занимают мест в FIFO перед i.
При повторном выборе выданное задание удаляется, остальные сохраняют
относительный порядок в резервном списке. Watch относится к одному i, Timeline объединяет их по общему времени.
-/
import Init

namespace Reservations

def ins (x : Int) : List Int → List Int
 | [] => [x]
 | a::r => min x a :: ins (max x a) r

def slots : List Int → List Int → List Int
 | [], _ => []
 | _, [] => []
 | a::r, p::q => a :: slots (ins (a+p) r) q

/-- Старт интересующего снимка после списка старших в резервном порядке. -/
def eta : List Int → List Int → Int
 | [], _ => 0
 | a::_, [] => a
 | a::r, p::q => eta (ins (a+p) r) q

inductive Close (e : Int) : List Int → List Int → Prop
 | nil : Close e [] []
 | cons {x y : Int} {xs ys} (le : x ≤ y+e) (rest : Close e xs ys) :
     Close e (x::xs) (y::ys)

theorem close_ins {e x y : Int} {u v : List Int}
    (h : Close e u v) (xy : x ≤ y+e) : Close e (ins x u) (ins y v) := by
   induction h generalizing x y with
   | nil => exact .cons xy .nil
   | cons le _ ih =>
     rw [ins,ins]
     exact .cons (by omega) (ih (by omega))

theorem close_eta {e : Int} {u v : List Int}
    (nn : 0 ≤ e) (h : Close e u v) (q : List Int) : eta u q ≤ eta v q + e := by
   induction q generalizing u v with
   | nil =>
     cases h with
     | nil => simp [eta,nn]
     | cons le _ => exact le
   | cons p q ih =>
     cases h with
     | nil => simp [eta,nn]
     | @cons a b xs ys le rest =>
       rw [eta,eta]
       exact ih (close_ins rest (by omega))

/-
  Между двумя решениями каждая прогнозируемая координата либо достигла
  фактического момента выдачи t', либо ещё больше него. Раннее фактическое
  освобождение может её уменьшить. Обновление записано после сортировки.
-/
inductive Refresh (t : Int) : List Int → List Int → Prop
 | nil : Refresh t [] []
 | cons {x y : Int} {xs ys} (le : x ≤ max t y) (rest : Refresh t xs ys) :
     Refresh t (x::xs) (y::ys)

theorem uniform {t b : Int} {x y : List Int} (obs : Refresh t x y)
    (earliest : ∀ z ∈ y, b ≤ z) : Close (max 0 (t-b)) x y := by
   induction obs with
   | nil => exact .nil
   | @cons a c u v le _ ih =>
     have h := earliest c (by simp)
     exact .cons (by omega) (ih (fun z hz => earliest z (by simp [hz])))

theorem refresh_eta {t b : Int} {x y : List Int} (obs : Refresh t x y)
    (earliest : ∀ z ∈ y, b ≤ z) (q : List Int) :
    eta x q ≤ eta y q + max 0 (t-b) :=
   close_eta (by omega) (uniform obs earliest) q

/-
  Весь интервал, на который реальное освобождение запаздывает относительно
  ранней оценки, относится к ошибке исполнителя, давшего эту оценку.
  Его остаток ошибки в момент t равен max(0, C - max(t,F)).
-/
def bank (F C : Nat → Int) (t : Int) : List Nat → Int
 | [] => 0
 | i::js => max 0 (C i - max t (F i)) + bank F C t js

theorem bank_nonneg (F C : Nat → Int) (t : Int) (jobs : List Nat) :
    0 ≤ bank F C t jobs := by
   induction jobs with
   | nil => exact Int.le_refl 0
   | cons i js ih => rw [bank]; omega

theorem bank_mono (F C : Nat → Int) {t u : Int} (h : t ≤ u) (jobs : List Nat) :
    bank F C u jobs ≤ bank F C t jobs := by
   induction jobs with
   | nil => exact Int.le_refl 0
   | cons i js ih => rw [bank,bank]; omega

theorem bank_step (F C : Nat → Int) {t u : Int} (h : t ≤ u)
    {i : Nat} {jobs : List Nat} (mem : i ∈ jobs) (actual : u ≤ C i) :
    max 0 (u-max t (F i)) + bank F C u jobs ≤ bank F C t jobs := by
   induction jobs with
   | nil => simp at mem
   | cons j js ih =>
     rw [bank,bank]
     rcases List.mem_cons.mp mem with e|rest
     · subst j
       have b := bank_mono F C h js
       omega
     · have b := ih rest
       omega

def errors (F C : Nat → Int) : List Nat → Int
 | [] => 0
 | i::js => max 0 (C i-F i) + errors F C js

theorem bank_initial (F C : Nat → Int) (t : Int) (jobs : List Nat) :
    bank F C t jobs ≤ errors F C jobs := by
   induction jobs with
   | nil => exact Int.le_refl 0
   | cons i js ih => rw [bank,errors]; omega

/-
  Параметры Watch — список ID, F и C как функции от ID, абсолютный срок,
  затем текущее время, доступности, префикс перед снимком, время его старта
  и сумма положительных сдвигов до этого старта. y — прогноз доступностей
  после выдачи другого задания, pre — новый резервный префикс перед i.
  Шаг от поступления до первой выдачи допускает y=x и pre=q.
  При нескольких свободных процессах следующая выдача мгновенна.
  Тогда свободное место не обязано иметь связанный с ним ID задания.
-/
inductive Watch (jobs : List Nat) (F C : Nat → Int) (due : Int) :
    Int → List Int → List Int → Int → Int → Prop
 | start {t : Int} {x q : List Int} (feasible : t ≤ eta x q) :
     Watch jobs F C due t x q t 0
 | sameTime {t s risk : Int} {x q y pre z : List Int}
     (plan : eta y pre ≤ max due (eta x q))
     (noPast : ∀ a ∈ y, t ≤ a) (refresh : Refresh t z y)
     (rest : Watch jobs F C due t z pre s risk) :
     Watch jobs F C due t x q s risk
 | wait {t u s risk : Int} {x q y pre z : List Int} {j : Nat}
     (plan : eta y pre ≤ max due (eta x q))
     (known : j ∈ jobs) (first : max t (F j) ∈ y)
     (earliest : ∀ a ∈ y, max t (F j) ≤ a)
     (time : t ≤ u) (busy : u ≤ C j)
     (refresh : Refresh u z y)
     (rest : Watch jobs F C due u z pre s risk) :
     Watch jobs F C due t x q s (max 0 (u-max t (F j)) + risk)

theorem planned {jobs : List Nat} {F C : Nat → Int} {due t s r : Int} {x q : List Int}
    (path : Watch jobs F C due t x q s r) :
    s ≤ max due (eta x q) + r ∧ 0 ≤ r ∧ r ≤ bank F C t jobs := by
   induction path with
   | @start t x q feasible =>
     have h := bank_nonneg F C t jobs
     exact ⟨by omega,by omega,h⟩
   | @sameTime t s risk x q y pre z plan noPast refresh _ ih =>
     have h := refresh_eta refresh noPast pre
     omega
   | @wait t u s risk x q y pre z j plan known _ earliest time busy refresh _ ih =>
     have h := refresh_eta refresh earliest pre
     have b := bank_step F C time known busy
     omega

theorem per_job {jobs : List Nat} {F C : Nat → Int} {due t s r : Int} {x q : List Int}
    (path : Watch jobs F C due t x q s r) :
    s ≤ max due (eta x q) + errors F C jobs := by
   have h := planned path
   have b := bank_initial F C t jobs
   omega

theorem hard_bound {jobs : List Nat} {F C : Nat → Int} {due t s r : Int} {x q : List Int}
    (path : Watch jobs F C due t x q s r) (good : ∀ i ∈ jobs, C i ≤ F i) :
    s ≤ max due (eta x q) := by
   have base : ∀ js : List Nat, (∀ i ∈ js, C i ≤ F i) → errors F C js = 0 := by
     intro js
     induction js with
     | nil => intro _; rfl
     | cons i js ih =>
       intro low
       have a := low i (by simp)
       have b := ih (fun j hj => low j (by simp [hj]))
       rw [errors]; omega
   have h := per_job path
   rw [base jobs good] at h
   omega

/-
  Пример. Два процесса, второй освободится через 400 мс. По отношению
  к текущему моменту сроки A, B и C равны 140, 141 и 180. Прогноз точен.
  Строки таблиц приводятся в порядке выдачи. Для сравнения с исходным
  планом необходимо восстановить принадлежность старта снимку.
-/
theorem first_only :
    (80:Int) ≤ 140 ∧
    slots [0,400] [85,82,80]=[0,85,167] ∧
    slots [0,400] [80,85,82]=[0,80,165] ∧
    slots [0,400] [82,85,80]=[0,82,167] ∧
    (165:Int)-141=24 ∧ (82:Int) ≤ 140 ∧ (167:Int) ≤ 180 := by decide

theorem beyond_candidate :
    slots [0,100] [300,200,400,100,100]=[0,100,300,300,400] ∧
    slots [0,100] [200,300,400,100,100]=[0,100,200,400,500] ∧
    (200:Int) ≤ 200 ∧ (100:Int) ≤ 200 ∧ (400:Int)>301 ∧ (500:Int)>400 := by decide

/-
  Для снимка в уже ожидающей очереди число старших либо не меняется,
  либо уменьшается. Расширение защищаемого префикса усиливает тест
  в одном и том же состоянии.
-/
theorem stays_inside {q r : List Nat} {k : Nat}
    (inside : q.length < k) (removed : r.Sublist q) : r.length < k :=
   Nat.lt_of_le_of_lt removed.length_le inside

def Accept (good : Nat → Prop) (n k : Nat) := ∀ i, i < n → i < k → good i

theorem nested {good : Nat → Prop} {n a b : Nat}
    (ab : a ≤ b) (test : Accept good n b) : Accept good n a :=
  fun i hi h => test i hi (Nat.lt_of_lt_of_le h ab)

theorem one {t due bound : Int} (older : t < due) :
    t+bound ≤ max due t ↔ t+bound ≤ due := by omega

/-- Первое решение при двух свободных местах не требует фиктивного снимка. -/
theorem simultaneous (F C : Nat → Int) :
    Watch [] F C 0 0 [0,0] [] 0 0 := by
   apply Watch.sameTime (y:=[0,80]) (pre:=[]) (z:=[0,80])
   · decide
   · intro a ha
     simp at ha
     omega
   · exact .cons (by decide) (.cons (by decide) .nil)
   · exact .start (by decide)

/-
  Совместная оценка для всех наблюдений в одном расписании.
  В rows включаются переходы с положительным временем при наличии
  защищаемых снимков. Нулевые по длительности переходы ничего не добавляют.
-/
structure Step where
  now : Int
  later : Int
  witness : Nat

def gap (F : Nat → Int) (s : Step) := max 0 (s.later - max s.now (F s.witness))

inductive Timeline (jobs : List Nat) (C : Nat → Int) : Int → List Step → Prop
 | nil {t : Int} : Timeline jobs C t []
 | cons {t : Int} {s : Step} {ss : List Step} (atOrAfter : t ≤ s.now)
     (order : s.now ≤ s.later) (inside : s.witness ∈ jobs)
     (running : s.later ≤ C s.witness) (tail : Timeline jobs C s.later ss) :
     Timeline jobs C t (s::ss)

def addUp {α : Type} (f : α → Int) : List α → Int
 | [] => 0
 | a::r => f a + addUp f r

theorem pooled {jobs : List Nat} {C : Nat → Int} {t : Int} {ss : List Step}
    (chain : Timeline jobs C t ss) (F : Nat → Int) :
    addUp (gap F) ss ≤ bank F C t jobs := by
   induction chain with
   | @nil t => exact bank_nonneg F C t jobs
   | @cons t s ss late le mem h _ ih =>
     have take := bank_step F C le mem h
     have m := bank_mono F C late jobs
     rw [addUp,gap]
     omega

structure View where
  entry : Int
  due : Int
  start : Int
  x : List Int
  before : List Int

def target (v : View) := max v.due (eta v.x v.before)
def extra (v : View) := max 0 (v.start-target v)
def initial (v : View) := max 0 (eta v.x v.before-v.due)
def lateTime (v : View) := max 0 (v.start-v.due)
def present (s : Step) (v : View) : Int :=
  if v.entry ≤ s.now ∧ s.now < v.start then 1 else 0
def bill (F : Nat → Int) (ss : List Step) (v : View) :=
   addUp (fun s => present s v * gap F s) ss
def volume (F : Nat → Int) (vs : List View) (s : Step) :=
   addUp (present s) vs * gap F s

theorem start_loss {jobs : List Nat} {F C : Nat → Int} {ss : List Step} {v : View}
    (record : Watch jobs F C v.due v.entry v.x v.before v.start (bill F ss v)) :
    extra v ≤ bill F ss v ∧ lateTime v ≤ initial v + extra v := by
   have p := planned record
   unfold extra lateTime initial target
   omega

theorem sum_compare {α : Type} {a b : α → Int} {xs : List α}
    (le : ∀ i ∈ xs, a i ≤ b i) : addUp a xs ≤ addUp b xs := by
   induction xs with
   | nil => exact Int.le_refl _
   | cons i xs ih =>
     rw [addUp,addUp]
     exact Int.add_le_add (le _ (by simp)) (ih fun j hj => le j (by simp [hj]))

theorem sum_plus {α : Type} (a b : α → Int) (xs : List α) :
    addUp (fun i => a i + b i) xs = addUp a xs + addUp b xs := by
   induction xs with
   | nil => rfl
   | cons i xs ih => simp only [addUp,ih]; omega

theorem transpose (F : Nat → Int) (ss : List Step) (vs : List View) :
    addUp (bill F ss) vs = addUp (volume F vs) ss := by
   induction ss with
   | nil =>
     induction vs with
     | nil => rfl
     | cons v vs ih =>
       simp only [addUp] at ih ⊢; rw [ih]; rfl
   | cons s ss ih =>
     have e : addUp (fun v => present s v * gap F s) vs = volume F vs s := by
       unfold volume
       clear ih
       induction vs with
       | nil => simp [addUp]
       | cons v vs ih => simp only [addUp,Int.add_mul,ih]
     change addUp (fun v => present s v * gap F s + bill F ss v) vs = _
     rw [sum_plus,e,ih,addUp]

theorem cap_volume {F : Nat → Int} {ss : List Step} {vs : List View} {k : Int}
    (bound : ∀ s ∈ ss, addUp (present s) vs ≤ k) :
    addUp (volume F vs) ss ≤ k * addUp (gap F) ss := by
   induction ss with
   | nil => simp [addUp]
   | cons s ss ih =>
     simp only [addUp, Int.mul_add]
     have nn : 0 ≤ gap F s := by unfold gap; omega
     exact Int.add_le_add (Int.mul_le_mul_of_nonneg_right (bound _ (by simp)) nn)
        (ih fun i hi => bound i (by simp [hi]))

theorem portfolio {jobs : List Nat} {F C : Nat → Int} {ss : List Step}
    {vs : List View} {t k : Int} (nn : 0 ≤ k) (chain : Timeline jobs C t ss)
    (bound : ∀ s ∈ ss, addUp (present s) vs ≤ k)
    (fits : ∀ v ∈ vs, Watch jobs F C v.due v.entry v.x v.before v.start (bill F ss v)) :
    addUp lateTime vs ≤ addUp initial vs + addUp extra vs ∧
    addUp extra vs ≤ addUp (volume F vs) ss ∧
    addUp (volume F vs) ss ≤ k * errors F C jobs := by
   have p := sum_compare (a:=lateTime) (b:=fun v => initial v + extra v) (xs:=vs)
      (fun v hv => (start_loss (fits v hv)).2)
   rw [sum_plus] at p
   have b := sum_compare (a:=extra) (b:=bill F ss) (xs:=vs)
      (fun v hv => (start_loss (fits v hv)).1)
   rw [transpose] at b
   have e := Int.le_trans (pooled chain F) (bank_initial F C t jobs)
   exact ⟨p,b,Int.le_trans (cap_volume bound) (Int.mul_le_mul_of_nonneg_left e nn)⟩

/-
  Осталось как минимум достаточно времени до освобождения второго
  процесса. Во всех трёх планах первые k работ длины 100 размещаются
  на одном и том же процессе. Запас у каждого снимка равен 80.
-/
def uniformStarts (a : Int) : Nat → List Int
 | 0 => []
 | n+1 => a :: uniformStarts (a+100) n

theorem serial (a r : Int) (n : Nat) (space : a+100*n ≤ r) :
    slots [a,r] (List.replicate n 100) = uniformStarts a n := by
   induction n generalizing a with
   | zero => rfl
   | succ n ih =>
     rw [List.replicate_succ,slots,ins,ins,uniformStarts]
     have h : a+100 ≤ r := by omega
     rw [Int.min_eq_left h, Int.max_eq_right h]
     exact congrArg (List.cons a) (ih _ (by omega))

def positiveShift : List Int → List Int → Int
 | a::xs, b::ys => max 0 (b-a) + positiveShift xs ys
 | _,_ => 0

theorem exactly (n : Nat) (a b : Int) (diff : b = a + 20) :
    positiveShift (uniformStarts a n) (uniformStarts b n) = 20*n := by
   induction n generalizing a b with
   | zero => rfl
   | succ n ih =>
     rw [uniformStarts,uniformStarts,positiveShift,ih _ _ (by omega)]
     omega

theorem tight_k (n : Nat) (t r : Int) (space : t+100+100*n ≤ r) :
    slots [t,r] (List.replicate n 100) = uniformStarts t n ∧
    slots [t+80,r] (List.replicate n 100) = uniformStarts (t+80) n ∧
    slots [t+100,r] (List.replicate n 100) = uniformStarts (t+100) n ∧
    positiveShift (slots [t+80,r] (List.replicate n 100))
                  (slots [t+100,r] (List.replicate n 100)) = (100-80 : Int)*n := by
   rw [serial t r n (by omega),serial (t+80) r n (by omega),serial (t+100) r n space]
   exact ⟨rfl,rfl,rfl,exactly n _ _ (by omega)⟩

theorem tight_two :
    slots [6000,6400] [100,100] = [6000,6100] ∧
    slots [6000,6400] [80,100,100] = [6000,6080,6180] ∧
    slots [6000,6400] [100,100,100] = [6000,6100,6200] ∧
    positiveShift [6080,6180] [6100,6200] = 40 := by decide

/-- Число превышений заданной величины. Время в целых единицах. -/
def above (z : Int) (v : View) : Int := if z < extra v then 1 else 0

theorem excess_count (z : Int) (vs : List View) :
    (z+1) * addUp (above z) vs ≤ addUp extra vs := by
   induction vs with
   | nil => simp [addUp]
   | cons v vs ih =>
     simp only [addUp,Int.mul_add]
     apply Int.add_le_add _ ih
     unfold above
     split
     · rw [Int.mul_one]; omega
     · rw [Int.mul_zero]; unfold extra; omega

/- Для двух снимков проверяем также все шаги Watch общей траектории. -/
namespace Tight
def ids := [0,1,2,3,4]
def F : Nat → Int
 | 0 => 6080
 | 1 => 6200
 | 2 => 6300
 | 3 => 6400
 | _ => 6000
def C (j : Nat) : Int := if j=0 then 6100 else F j
def first : View := ⟨6000,6080,6100,[6000,6400],[]⟩
def second : View := ⟨6000,6180,6200,[6000,6400],[100]⟩
def rows : List Step := [⟨6000,6100,0⟩,⟨6100,6200,1⟩]
def pair : List View := [first,second]

theorem calendar : Timeline ids C 6000 rows := by
   unfold rows
   exact .cons (by decide) (by decide) (by decide) (by decide)
     (.cons (by decide) (by decide) (by decide) (by decide) .nil)

theorem fits (v : View) (hv : v ∈ pair) :
    Watch ids F C v.due v.entry v.x v.before v.start (bill F rows v) := by
   simp only [pair,List.mem_cons,List.not_mem_nil,or_false] at hv
   rcases hv with rfl|rfl
   · change Watch ids F C 6080 6000 [6000,6400] [] 6100 (max 0 (6100-max 6000 (F 0))+0)
     apply Watch.wait (u:=6100) (j:=0) (pre:=[]) (y:=[6080,6400]) (z:=[6100,6400])
     · decide
     · decide
     · decide
     · simp [F]; omega
     · decide
     · decide
     · exact .cons (by decide) (.cons (by decide) .nil)
     · exact .start (by decide)
   · change Watch ids F C 6180 6000 [6000,6400] [100] 6200
       (max 0 (6100-max 6000 (F 0))+(max 0 (6200-max 6100 (F 1))+0))
     apply Watch.wait (u:=6100) (j:=0) (pre:=[100]) (y:=[6080,6400]) (z:=[6100,6400])
     · decide
     · decide
     · decide
     · simp [F]; omega
     · decide
     · decide
     · exact .cons (by decide) (.cons (by decide) .nil)
     apply Watch.wait (u:=6200) (j:=1) (pre:=[]) (y:=[6200,6400]) (z:=[6200,6400])
     · decide
     · decide
     · decide
     · simp [F]; omega
     · decide
     · decide
     · exact .cons (by decide) (.cons (by decide) .nil)
     · exact .start (by decide)

theorem equality :
    addUp lateTime pair = 40 ∧ addUp initial pair = 0 ∧
    addUp extra pair = 2 * errors F C ids ∧ errors F C ids = 20 ∧
    addUp (volume F pair) rows = 40 ∧
    (∀ s ∈ rows, addUp (present s) pair ≤ 2) := by
   refine ⟨by decide,by decide,by decide,by decide,by decide,?_⟩
   intro s hs
   simp only [rows,List.mem_cons,List.not_mem_nil,or_false] at hs
   rcases hs with rfl|rfl <;> decide

end Tight

end Reservations
